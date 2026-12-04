using System.Threading.RateLimiting;
using Microsoft.AspNetCore.CookiePolicy;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Serilog;
using Vogel.Server.Components;
using Vogel.Server.Configuration;
using Vogel.Server.Filters;
using Vogel.Server.Middleware;
using Vogel.Server.Services;
using Vogel.Server.Services.MicroId;
using Vogel.Shared.Services;

var builder = WebApplication.CreateBuilder(args);

// Configuración de Serilog para registro estructurado.
// Los niveles mínimos, sinks (consola/archivo), rotación diaria y retención
// se definen en la sección "Serilog" de appsettings.json.
builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services));

// Configuración de cookies seguras (OWASP / CWE)
builder.Services.Configure<CookiePolicyOptions>(options =>
{
    options.HttpOnly = HttpOnlyPolicy.Always;
    options.Secure = CookieSecurePolicy.Always;
    options.MinimumSameSitePolicy = SameSiteMode.Strict;
});

// Información de instancia del servidor para invalidación de sesiones al reiniciarse
builder.Services.AddSingleton<ServerSessionInfo>();

// Servicio de datos simulados local y almacén de sesiones en memoria (soporte para modo Mock)
builder.Services.AddSingleton<IMockDataService, MockDataService>();
builder.Services.AddSingleton<MockSessionStore>();

// Configuración y clientes HTTP para integración con MicroID
builder.Services.AddOptions<MicroIdOptions>()
    .Bind(builder.Configuration.GetSection(MicroIdOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddHttpClient(MicroIdSystemKeyProvider.HttpClientName, (sp, client) =>
{
    var opts = sp.GetRequiredService<IOptions<MicroIdOptions>>().Value;
    client.BaseAddress = new Uri(opts.BaseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(opts.TimeoutSeconds);
});

builder.Services.AddSingleton<IMicroIdSystemKeyProvider, MicroIdSystemKeyProvider>();

builder.Services.AddHttpClient<IMicroIdApiClient, MicroIdApiClient>((sp, client) =>
{
    var opts = sp.GetRequiredService<IOptions<MicroIdOptions>>().Value;
    client.BaseAddress = new Uri(opts.BaseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(opts.TimeoutSeconds);
});

// Autorización exclusiva de administrador del sistema base MICROID y del sistema configurado (Api [MicroID] por defecto, Mock explícito)
builder.Services.AddScoped<MicroIdSystemAdminAuthorizationService>();
builder.Services.AddScoped<MockSystemAdminAuthorizationService>(sp =>
{
    var opts = sp.GetRequiredService<IOptions<MicroIdOptions>>().Value;
    var configuredSystemId = opts.SystemNumericId > 0
        ? opts.SystemNumericId
        : MockDataService.MicroIdBaseSystemId;
    return new MockSystemAdminAuthorizationService(
        sp.GetRequiredService<IMockDataService>(),
        sp.GetRequiredService<MockSessionStore>(),
        sp.GetRequiredService<ILogger<MockSystemAdminAuthorizationService>>(),
        configuredSystemId);
});
builder.Services.AddScoped<ISystemAdminAuthorizationService>(sp =>
{
    var configuration = sp.GetRequiredService<IConfiguration>();
    var authProvider = configuration.GetValue<string>("AuthProvider", "Api") ?? "Api";

    return string.Equals(authProvider, "Mock", StringComparison.OrdinalIgnoreCase)
        ? sp.GetRequiredService<MockSystemAdminAuthorizationService>()
        : sp.GetRequiredService<MicroIdSystemAdminAuthorizationService>();
});

// Proveedores de autenticación desacoplados para el BFF (Api [MicroID] por defecto, Mock explícito)
builder.Services.AddScoped<MicroIdAuthService>();
builder.Services.AddScoped<MockAuthProviderService>();
builder.Services.AddScoped<IAuthProviderService>(sp =>
{
    var configuration = sp.GetRequiredService<IConfiguration>();
    var authProvider = configuration.GetValue<string>("AuthProvider", "Api") ?? "Api";

    return string.Equals(authProvider, "Mock", StringComparison.OrdinalIgnoreCase)
        ? sp.GetRequiredService<MockAuthProviderService>()
        : sp.GetRequiredService<MicroIdAuthService>();
});

// Autorización granular RBAC agnóstica al proveedor para el BFF
builder.Services.AddScoped<IPrivilegeAuthorizationService, PrivilegeAuthorizationService>();

// Proveedores de administración de privilegios desacoplados para el BFF (Api [MicroID] por defecto, Mock explícito)
builder.Services.AddScoped<MicroIdPrivilegeAdminService>();
builder.Services.AddSingleton<MockPrivilegeAdminService>();
builder.Services.AddScoped<IPrivilegeAdminProviderService>(sp =>
{
    var configuration = sp.GetRequiredService<IConfiguration>();
    var authProvider = configuration.GetValue<string>("AuthProvider", "Api") ?? "Api";

    return string.Equals(authProvider, "Mock", StringComparison.OrdinalIgnoreCase)
        ? sp.GetRequiredService<MockPrivilegeAdminService>()
        : sp.GetRequiredService<MicroIdPrivilegeAdminService>();
});

// Proveedores de administración de sistemas soportados desacoplados para el BFF (Api [MicroID] por defecto, Mock explícito)
builder.Services.AddScoped<MicroIdSystemAdminService>();
builder.Services.AddSingleton<MockSystemAdminService>();
builder.Services.AddScoped<ISystemAdminProviderService>(sp =>
{
    var configuration = sp.GetRequiredService<IConfiguration>();
    var authProvider = configuration.GetValue<string>("AuthProvider", "Api") ?? "Api";

    return string.Equals(authProvider, "Mock", StringComparison.OrdinalIgnoreCase)
        ? sp.GetRequiredService<MockSystemAdminService>()
        : sp.GetRequiredService<MicroIdSystemAdminService>();
});

// Proveedores de administración de roles desacoplados para el BFF (Api [MicroID] por defecto, Mock explícito)
builder.Services.AddScoped<MicroIdRoleAdminService>();
builder.Services.AddSingleton<MockRoleAdminService>();
builder.Services.AddScoped<IRoleAdminProviderService>(sp =>
{
    var configuration = sp.GetRequiredService<IConfiguration>();
    var authProvider = configuration.GetValue<string>("AuthProvider", "Api") ?? "Api";

    return string.Equals(authProvider, "Mock", StringComparison.OrdinalIgnoreCase)
        ? sp.GetRequiredService<MockRoleAdminService>()
        : sp.GetRequiredService<MicroIdRoleAdminService>();
});

// Proveedores de administración de usuarios desacoplados para el BFF (Api [MicroID] por defecto, Mock explícito)
builder.Services.AddScoped<MicroIdUserAdminService>();
builder.Services.AddSingleton<MockUserAdminService>(sp =>
{
    var opts = sp.GetRequiredService<IOptions<MicroIdOptions>>().Value;
    var configuredSystemId = opts.SystemNumericId > 0 ? opts.SystemNumericId : MockDataService.MicroIdBaseSystemId;
    var configuredSystemCode = !string.IsNullOrWhiteSpace(opts.SystemId) ? opts.SystemId.Trim() : "MICROID";
    return new MockUserAdminService(
        sp.GetRequiredService<IMockDataService>(),
        sp.GetRequiredService<MockSessionStore>(),
        sp.GetRequiredService<ILogger<MockUserAdminService>>(),
        configuredSystemId,
        configuredSystemCode);
});
builder.Services.AddScoped<IUserAdminProviderService>(sp =>
{
    var configuration = sp.GetRequiredService<IConfiguration>();
    var authProvider = configuration.GetValue<string>("AuthProvider", "Api") ?? "Api";

    return string.Equals(authProvider, "Mock", StringComparison.OrdinalIgnoreCase)
        ? sp.GetRequiredService<MockUserAdminService>()
        : sp.GetRequiredService<MicroIdUserAdminService>();
});

// Cliente HTTP del BFF hacia el Backend de negocio y autenticación externo
var apiBackendBaseUrl = builder.Configuration["ApiBackend:BaseUrl"];
builder.Services.AddHttpClient<IBackendApiService, BackendApiService>(client =>
{
    if (!string.IsNullOrWhiteSpace(apiBackendBaseUrl))
    {
        var baseUrl = apiBackendBaseUrl.TrimEnd('/') + "/";
        client.BaseAddress = new Uri(baseUrl);
    }
});

// Servicios de soporte de controladores API con filtro global de excepciones
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add<GlobalExceptionFilter>();
});

// Rate limiting estricto para endpoints críticos de autenticación (anti brute-force)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.ContentType = "application/json; charset=utf-8";
        await context.HttpContext.Response.WriteAsJsonAsync(new
        {
            success = false,
            message = "Demasiadas solicitudes. Intente nuevamente más tarde."
        }, cancellationToken);
    };

    options.AddPolicy("AuthStrict", httpContext =>
    {
        var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: remoteIp,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 15,
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });

    options.AddPolicy("AdminMutation", httpContext =>
    {
        var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"admin-mut:{remoteIp}",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});

// Servicios de Blazor Web App con soporte de componentes interactivos WebAssembly
builder.Services.AddRazorComponents()
    .AddInteractiveWebAssemblyComponents();

var app = builder.Build();

// Inyección de Cabeceras HTTP de Seguridad (CSP, X-Frame-Options, etc.)
app.UseSecurityHeaders();

// Aplicación de políticas de cookies
app.UseCookiePolicy();

// Configuración del pipeline de solicitudes HTTP
if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

// Registro estructurado y resumido de cada solicitud HTTP (una línea por request)
app.UseSerilogRequestLogging();

app.UseRateLimiter();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapControllers();
app.MapRazorComponents<App>()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(Vogel.Client._Imports).Assembly);

app.Run();
