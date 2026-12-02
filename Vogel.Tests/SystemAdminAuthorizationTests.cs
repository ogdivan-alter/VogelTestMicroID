using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vogel.Server.Configuration;
using Vogel.Server.Middleware;
using Vogel.Server.Models.MicroId;
using Vogel.Server.Services;
using Vogel.Server.Services.MicroId;
using Vogel.Shared.DTOs;
using Vogel.Shared.Services;

namespace Vogel.Tests;

/// <summary>
/// Pruebas unitarias para MicroIdSystemAdminAuthorizationService, MockSystemAdminAuthorizationService,
/// exclusión del privilegio /admsec/system en MicroIdAuthService / MockAuthProviderService y
/// cabeceras no-store en SecurityHeadersMiddleware (Fase 8 - T8.2).
/// </summary>
public class SystemAdminAuthorizationTests
{
    private static string BuildUnsignedJwt(string preferredUsername)
    {
        var header = Base64UrlEncode("""{"alg":"RS256","typ":"JWT"}""");
        var payload = Base64UrlEncode(JsonSerializer.Serialize(new { preferred_username = preferredUsername, sub = "uid-1" }));
        return $"{header}.{payload}.sig";
    }

    private static string Base64UrlEncode(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    [Fact]
    public async Task MicroIdSystemAdminAuth_WhenUserHasNoActiveAdminRoleInMicroId_ShouldFailClosed403()
    {
        var api = new QueueApiClient();
        // IsMicroIdSystemAdminAsync: /auth -> /user/get -> /user/listrole (sin roles admin)
        api.Enqueue(new MicroIdApiResult<AuthValidateResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new AuthValidateResponse(Array.Empty<PrivilegeNodeDto>())));
        api.Enqueue(new MicroIdApiResult<UserDetailResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new UserDetailResponse { IdUser = 2, Username = "carlos.gomez", Status = "A" }));
        api.Enqueue(new MicroIdApiResult<MicroIdListUserRolesResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdListUserRolesResponse(1, 2, [], 0)));

        // AuthorizeMicroIdSystemAdminAsync: /auth -> /user/get -> /user/listrole (rol inactivo o is_admin=false)
        api.Enqueue(new MicroIdApiResult<AuthValidateResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new AuthValidateResponse(Array.Empty<PrivilegeNodeDto>())));
        api.Enqueue(new MicroIdApiResult<UserDetailResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new UserDetailResponse { IdUser = 2, Username = "carlos.gomez", Status = "A" }));
        api.Enqueue(new MicroIdApiResult<MicroIdListUserRolesResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdListUserRolesResponse(
                1,
                2,
                [new MicroIdUserRoleItemResponse(2, 2, 1, "MICROID_TEST", "Test", null, "A", false, DateTimeOffset.UtcNow, "SYSTEM")],
                1)));

        var options = Options.Create(new MicroIdOptions
        {
            BaseUrl = "http://localhost:8021",
            SystemId = "MICROID",
            SystemNumericId = 1
        });

        var service = new MicroIdSystemAdminAuthorizationService(api, options, NullLogger<MicroIdSystemAdminAuthorizationService>.Instance);
        var jwt = BuildUnsignedJwt("carlos.gomez");

        Assert.False(await service.IsMicroIdSystemAdminAsync(jwt, "carlos.gomez"));

        var authz = await service.AuthorizeMicroIdSystemAdminAsync(jwt);
        Assert.False(authz.IsAuthorized);
        Assert.Equal(StatusCodes.Status403Forbidden, authz.StatusCode);
    }

    [Fact]
    public async Task MicroIdSystemAdminAuth_WhenSystemIsNotBaseMicroId_ShouldFailClosed403()
    {
        var api = new QueueApiClient();
        api.Enqueue(new MicroIdApiResult<AuthValidateResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new AuthValidateResponse(Array.Empty<PrivilegeNodeDto>())));

        var options = Options.Create(new MicroIdOptions
        {
            BaseUrl = "http://localhost:8021",
            SystemId = "VOGEL_PORTAL",
            SystemNumericId = 2
        });

        var service = new MicroIdSystemAdminAuthorizationService(api, options, NullLogger<MicroIdSystemAdminAuthorizationService>.Instance);
        var jwt = BuildUnsignedJwt("admin_user");

        Assert.False(await service.IsMicroIdSystemAdminAsync(jwt, "admin_user"));
        var authz = await service.AuthorizeMicroIdSystemAdminAsync(jwt);
        Assert.False(authz.IsAuthorized);
        Assert.Equal(StatusCodes.Status403Forbidden, authz.StatusCode);
    }

    [Fact]
    public async Task MicroIdSystemAdminAuth_WhenUserHasActiveAdminRoleInMicroId_ShouldAuthorize()
    {
        var adminRole = new MicroIdUserRoleItemResponse(
            IdUserRole: 1,
            IdRole: 1,
            IdSystem: 1,
            Codename: "MICROID_ADMIN",
            Name: "Administrador MicroID",
            Description: null,
            Status: "A",
            IsAdmin: true,
            DateCreation: DateTimeOffset.UtcNow,
            UserCreation: "SYSTEM");

        var api = new QueueApiClient();
        // IsMicroIdSystemAdminAsync: /auth -> /user/get -> /user/listrole
        api.Enqueue(new MicroIdApiResult<AuthValidateResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new AuthValidateResponse(Array.Empty<PrivilegeNodeDto>())));
        api.Enqueue(new MicroIdApiResult<UserDetailResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new UserDetailResponse { IdUser = 1, Username = "admin_user", Status = "A" }));
        api.Enqueue(new MicroIdApiResult<MicroIdListUserRolesResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdListUserRolesResponse(1, 1, [adminRole], 1)));

        // AuthorizeMicroIdSystemAdminAsync: /auth -> /user/get -> /user/listrole
        api.Enqueue(new MicroIdApiResult<AuthValidateResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new AuthValidateResponse(Array.Empty<PrivilegeNodeDto>())));
        api.Enqueue(new MicroIdApiResult<UserDetailResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new UserDetailResponse { IdUser = 1, Username = "admin_user", Status = "A" }));
        api.Enqueue(new MicroIdApiResult<MicroIdListUserRolesResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdListUserRolesResponse(1, 1, [adminRole], 1)));

        var options = Options.Create(new MicroIdOptions
        {
            BaseUrl = "http://localhost:8021",
            SystemId = "MICROID",
            SystemNumericId = 1
        });

        var service = new MicroIdSystemAdminAuthorizationService(api, options, NullLogger<MicroIdSystemAdminAuthorizationService>.Instance);
        var jwt = BuildUnsignedJwt("admin_user");

        Assert.True(await service.IsMicroIdSystemAdminAsync(jwt, "admin_user"));
        var authz = await service.AuthorizeMicroIdSystemAdminAsync(jwt);
        Assert.True(authz.IsAuthorized);
        Assert.Equal(StatusCodes.Status200OK, authz.StatusCode);
    }

    [Fact]
    public async Task MicroIdSystemAdminAuth_WhenJwtInvalidOrMicroIdRejects_ShouldReturn401()
    {
        var api = new QueueApiClient();
        api.Enqueue(new MicroIdApiResult<AuthValidateResponse>(
            HttpStatusCode.Unauthorized,
            MicroIdResponseCodes.AuthFailed,
            "Expired",
            null));

        var options = Options.Create(new MicroIdOptions
        {
            BaseUrl = "http://localhost:8021",
            SystemId = "MICROID",
            SystemNumericId = 1
        });

        var service = new MicroIdSystemAdminAuthorizationService(api, options, NullLogger<MicroIdSystemAdminAuthorizationService>.Instance);

        var malformed = await service.AuthorizeMicroIdSystemAdminAsync("not-a-jwt");
        Assert.False(malformed.IsAuthorized);
        Assert.Equal(StatusCodes.Status401Unauthorized, malformed.StatusCode);

        var expired = await service.AuthorizeMicroIdSystemAdminAsync(BuildUnsignedJwt("admin_user"));
        Assert.False(expired.IsAuthorized);
        Assert.Equal(StatusCodes.Status401Unauthorized, expired.StatusCode);
    }

    [Fact]
    public async Task MockAuthAndSystemAdminAuth_NonAdminSysUser_ShouldExcludeSystemPrivilegeAndDeny403()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        var sysAdminAuth = new MockSystemAdminAuthorizationService(
            mockData,
            sessionStore,
            NullLogger<MockSystemAdminAuthorizationService>.Instance);
        var authProvider = new MockAuthProviderService(
            mockData,
            sessionStore,
            sysAdminAuth,
            NullLogger<MockAuthProviderService>.Instance);

        // 1. Login de non_admin_sys_user (posee adm_system en MockDataService pero NO tiene rol is_admin en MICROID)
        var loginNonAdmin = await authProvider.LoginAsync(new LoginRequestDto
        {
            Username = "non_admin_sys_user",
            Password = "NonAdminSys2026*"
        });

        Assert.True(loginNonAdmin.Success);
        Assert.NotNull(loginNonAdmin.User);
        Assert.False(loginNonAdmin.User!.IsMicroIdSystemAdmin);
        Assert.DoesNotContain(loginNonAdmin.User.Privileges, p =>
            string.Equals(p.Action.Trim('/'), "admsec/system", StringComparison.OrdinalIgnoreCase));

        var privNonAdmin = await authProvider.GetPrivilegesAsync(loginNonAdmin.Token!);
        Assert.True(privNonAdmin.Success);
        Assert.DoesNotContain(privNonAdmin.Data!.Privileges, p =>
            string.Equals(p.Action.Trim('/'), "admsec/system", StringComparison.OrdinalIgnoreCase));

        var authzNonAdmin = await sysAdminAuth.AuthorizeMicroIdSystemAdminAsync(loginNonAdmin.Token!);
        Assert.False(authzNonAdmin.IsAuthorized);
        Assert.Equal(StatusCodes.Status403Forbidden, authzNonAdmin.StatusCode);

        // Issue #13: non_admin_sys_user tampoco tiene rol admin en MICROID (sistema 1),
        // por tanto /admsec/priv, /admsec/role y /admsec/user también se excluyen y rechazan con 403
        Assert.False(loginNonAdmin.User.IsSystemAdmin);
        foreach (var restricted in new[] { "admsec/priv", "admsec/role", "admsec/user" })
        {
            Assert.DoesNotContain(loginNonAdmin.User.Privileges, p =>
                string.Equals(p.Action.Trim('/'), restricted, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(privNonAdmin.Data.Privileges, p =>
                string.Equals(p.Action.Trim('/'), restricted, StringComparison.OrdinalIgnoreCase));
        }

        var cfgAuthzNonAdmin = await sysAdminAuth.AuthorizeConfiguredSystemAdminAsync(loginNonAdmin.Token!);
        Assert.False(cfgAuthzNonAdmin.IsAuthorized);
        Assert.Equal(StatusCodes.Status403Forbidden, cfgAuthzNonAdmin.StatusCode);

        // Issue #12: non_admin_sys_user SÍ es admin en sistema 2 (VOGEL_PORTAL), pero NO admin de MicroID:
        // puede operar en sistema 2, pero recibe 403 anti-BOLA si intenta solicitar otro sistema (p. ej. sistema 1 o 3)
        var portalSysAdminAuth = new MockSystemAdminAuthorizationService(
            mockData,
            sessionStore,
            NullLogger<MockSystemAdminAuthorizationService>.Instance,
            configuredSystemId: 2);
        var portalOwn = await portalSysAdminAuth.AuthorizeAndResolveTargetSystemAsync(loginNonAdmin.Token!, 2);
        Assert.True(portalOwn.IsAuthorized);
        Assert.Equal(2, portalOwn.TargetSystemId);

        var portalCrossSystem = await portalSysAdminAuth.AuthorizeAndResolveTargetSystemAsync(loginNonAdmin.Token!, 1);
        Assert.False(portalCrossSystem.IsAuthorized);
        Assert.Equal(StatusCodes.Status403Forbidden, portalCrossSystem.StatusCode);

        // 2. Login de admin (sí tiene rol microid_admin con is_admin = true en MICROID)
        var loginAdmin = await authProvider.LoginAsync(new LoginRequestDto
        {
            Username = "admin",
            Password = "Vogel2026*"
        });

        Assert.True(loginAdmin.Success);
        Assert.True(loginAdmin.User!.IsMicroIdSystemAdmin);
        Assert.Contains(loginAdmin.User.Privileges, p =>
            string.Equals(p.Action.Trim('/'), "admsec/system", StringComparison.OrdinalIgnoreCase));

        var authzAdmin = await sysAdminAuth.AuthorizeMicroIdSystemAdminAsync(loginAdmin.Token!);
        Assert.True(authzAdmin.IsAuthorized);
    }

    [Fact]
    public async Task MicroIdAuthService_WhenUserIsNotMicroIdAdmin_ShouldExcludeSystemPrivilegeInLoginAndGetPrivileges()
    {
        var jwt = BuildUnsignedJwt("operador");
        var nodes = new List<PrivilegeNodeDto>
        {
            new(205, 3, "adm_system", "Seguridad", "Sistemas", "/admsec/system", "icons/roles.svg",
                new MicroIdPrivilegeAccess(true, true, true, true, false, false, false)),
            new(206, 3, "adm_role", "Seguridad", "Roles", "/admsec/role", "icons/roles.svg",
                new MicroIdPrivilegeAccess(true, true, true, true, false, false, false))
        };

        var api = new QueueApiClient();
        api.Enqueue(new MicroIdApiResult<MicroIdLoginResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdLoginResponse(jwt, null, nodes)));
        api.Enqueue(new MicroIdApiResult<UserDetailResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new UserDetailResponse { IdUser = 10, Username = "operador", FirstName = "Op", Sysauth = "self", Email = "op@vogel.local" }));
        api.Enqueue(new MicroIdApiResult<AuthValidateResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new AuthValidateResponse(nodes)));

        var nonAdminService = new FixedSystemAdminAuth(isMicroIdAdmin: false, isSystemAdmin: true);
        var authService = new MicroIdAuthService(api, nonAdminService, NullLogger<MicroIdAuthService>.Instance);

        var login = await authService.LoginAsync(new LoginRequestDto { Username = "operador", Password = "Secret!" });
        Assert.True(login.Success);
        Assert.False(login.User!.IsMicroIdSystemAdmin);
        Assert.True(login.User.IsSystemAdmin);
        Assert.Single(login.User.Privileges);
        Assert.Equal("/admsec/role", login.User.Privileges[0].Action);

        var privs = await authService.GetPrivilegesAsync(jwt);
        Assert.True(privs.Success);
        Assert.Single(privs.Data!.Privileges);
        Assert.Equal("/admsec/role", privs.Data.Privileges[0].Action);
    }

    [Theory]
    [InlineData("/api/systems", true)]
    [InlineData("/api/v1/systems/5", true)]
    [InlineData("/api/roles", true)]
    [InlineData("/api/v1/roles/3", true)]
    [InlineData("/api/users", true)]
    [InlineData("/api/v1/users/9", true)]
    [InlineData("/icons/plus.svg", false)]
    public void SecurityHeadersMiddleware_IsNoCacheApiPath_ShouldCoverSystemRoleAndUserEndpoints(string path, bool expected)
    {
        Assert.Equal(expected, SecurityHeadersMiddleware.IsNoCacheApiPath(new PathString(path)));
    }

    private sealed class FixedSystemAdminAuth(bool isMicroIdAdmin, bool? isSystemAdmin = null) : ISystemAdminAuthorizationService
    {
        private readonly bool _isSystemAdmin = isSystemAdmin ?? isMicroIdAdmin;

        public Task<bool> IsMicroIdSystemAdminAsync(string token, string? username = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(isMicroIdAdmin);

        public Task<SystemAdminAuthorizationResult> AuthorizeMicroIdSystemAdminAsync(string token, CancellationToken cancellationToken = default) =>
            Task.FromResult(isMicroIdAdmin
                ? new SystemAdminAuthorizationResult(true, 200, null)
                : new SystemAdminAuthorizationResult(false, 403, new BackendErrorDto(403, "Forbidden")));

        public Task<bool> IsConfiguredSystemAdminAsync(string token, string? username = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(_isSystemAdmin);

        public Task<SystemAdminAuthorizationResult> AuthorizeConfiguredSystemAdminAsync(string token, CancellationToken cancellationToken = default) =>
            Task.FromResult(_isSystemAdmin
                ? new SystemAdminAuthorizationResult(true, 200, null)
                : new SystemAdminAuthorizationResult(false, 403, new BackendErrorDto(403, "Forbidden")));

        public Task<TargetSystemResolutionResult> AuthorizeAndResolveTargetSystemAsync(string token, int? requestedSystemId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_isSystemAdmin
                ? new TargetSystemResolutionResult(true, 200, requestedSystemId, null)
                : new TargetSystemResolutionResult(false, 403, null, new BackendErrorDto(403, "Forbidden")));
    }

    private sealed class QueueApiClient : IMicroIdApiClient
    {
        private readonly Queue<object> _queue = new();

        public void Enqueue<T>(MicroIdApiResult<T> item) => _queue.Enqueue(item);

        public Task<MicroIdApiResult<TResponse>> PostAsync<TRequest, TResponse>(
            string endpoint,
            TRequest payload,
            string? bearerToken = null,
            CancellationToken cancellationToken = default)
        {
            var next = _queue.Dequeue();
            return Task.FromResult((MicroIdApiResult<TResponse>)next);
        }
    }
}
