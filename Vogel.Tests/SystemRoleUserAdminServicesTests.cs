using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vogel.Server.Configuration;
using Vogel.Server.Models.MicroId;
using Vogel.Server.Services;
using Vogel.Server.Services.MicroId;
using Vogel.Shared.DTOs;
using Vogel.Shared.Services;

namespace Vogel.Tests;

/// <summary>
/// Pruebas unitarias para los proveedores Api (MicroID) y Mock de System, Role y User (Fase 8 - T8.3).
/// Cubre anti-BOLA/IDOR, bloqueo de inactivación de MICROID, auto-vinculación /sysusr/create,
/// bloqueo de auto-inactivación de usuario y cero registro de contraseñas en logs.
/// </summary>
public class SystemRoleUserAdminServicesTests
{
    private static MicroIdOptions CreateOptions(int sysNumericId = 1, string sysId = "MICROID") => new()
    {
        BaseUrl = "http://localhost:8021",
        SystemId = sysId,
        SystemNumericId = sysNumericId,
        TimeoutSeconds = 30,
        CredRenovation = "MONTHLY"
    };

    private static string BuildJwt(string username)
    {
        var header = Base64Url("""{"alg":"RS256","typ":"JWT"}""");
        var payload = Base64Url(JsonSerializer.Serialize(new { preferred_username = username }));
        return $"{header}.{payload}.sig";
    }

    private static string Base64Url(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // =========================================================================
    // System Providers (Api + Mock)
    // =========================================================================

    [Fact]
    public async Task MicroIdSystemAdminService_DeactivateBaseMicroIdByIdOrAlias_ShouldBlock422WithoutCallingDelete()
    {
        var api = new QueueApiClient();
        var service = new MicroIdSystemAdminService(api, NullLogger<MicroIdSystemAdminService>.Instance);

        // 1. Por ID == 1
        var byId = await service.DeactivateSystemAsync("jwt", 1);
        Assert.False(byId.Success);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, byId.StatusCode);
        Assert.Equal(0, api.CallCount);

        // 2. Por alias == MICROID aunque tenga otro ID
        api.Enqueue(new MicroIdApiResult<MicroIdSystemDetailResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdSystemDetailResponse(99, "MICROID", "MicroID Core", ["self"], false, "A", DateTimeOffset.UtcNow, "SYSTEM")));

        var byAlias = await service.DeactivateSystemAsync("jwt", 99);
        Assert.False(byAlias.Success);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, byAlias.StatusCode);
        Assert.Equal(1, api.CallCount);
        Assert.Equal("supsys/get", api.LastEndpoint);
    }

    [Fact]
    public async Task MockSystemAdminService_FullCrudLifecycleAndBaseSystemProtection_ShouldSucceed()
    {
        var store = new MockSessionStore();
        store.RegisterSession("tok-admin", "admin");
        var service = new MockSystemAdminService(new MockDataService(), store, NullLogger<MockSystemAdminService>.Instance);

        // Protección MICROID (ID 1)
        var baseDel = await service.DeactivateSystemAsync("tok-admin", 1);
        Assert.False(baseDel.Success);
        Assert.Equal(422, baseDel.StatusCode);

        // Create
        var create = await service.CreateSystemAsync("tok-admin", new CreateSystemRequestDto
        {
            Alias = "NEW_APP",
            Name = "Nueva App",
            AuthOptions = ["self", "OIDC"],
            AllowSelfRegistration = true
        });
        Assert.True(create.Success);
        Assert.Equal(201, create.StatusCode);
        var id = create.Data!.IdSystem;

        // Duplicate alias -> 422
        var dup = await service.CreateSystemAsync("tok-admin", new CreateSystemRequestDto
        {
            Alias = "new_app",
            Name = "Duplicado",
            AuthOptions = ["self"]
        });
        Assert.False(dup.Success);
        Assert.Equal(422, dup.StatusCode);

        // Update -> Get -> Deactivate -> Reactivate
        Assert.True((await service.UpdateSystemAsync("tok-admin", id, new UpdateSystemRequestDto
        {
            Name = "Nueva App v2",
            AuthOptions = ["LDAP"],
            AllowSelfRegistration = false
        })).Success);

        var detail = await service.GetSystemAsync("tok-admin", id);
        Assert.True(detail.Success);
        Assert.Equal("Nueva App v2", detail.Data!.Name);
        Assert.Single(detail.Data.AuthOptions, "LDAP");

        Assert.True((await service.DeactivateSystemAsync("tok-admin", id)).Success);
        Assert.Equal(404, (await service.GetSystemAsync("tok-admin", id)).StatusCode);

        var reactivated = await service.ReactivateSystemAsync("tok-admin", id);
        Assert.True(reactivated.Success);
        Assert.Equal("A", reactivated.Data!.Status);
    }

    // =========================================================================
    // Role Providers (Api + Mock) — Anti-BOLA/IDOR
    // =========================================================================

    [Fact]
    public async Task MicroIdRoleAdminService_AntiBola_CrossSystemRole_ShouldBlockGetUpdateDeleteAndReactivate()
    {
        var api = new QueueApiClient();
        var foreignRole = new MicroIdRoleDetailResponse(
            IdRole: 88,
            IdSystem: 999,
            Codename: "foreign_role",
            Name: "Rol Externo",
            Description: null,
            Status: "A",
            IsAdmin: true,
            DateCreation: DateTimeOffset.UtcNow,
            UserCreation: "SYSTEM");

        // Get -> 404
        api.Enqueue(new MicroIdApiResult<MicroIdRoleDetailResponse>(HttpStatusCode.OK, MicroIdResponseCodes.Success, "OK", foreignRole));
        // Update ownership check -> 404 without calling role/update
        api.Enqueue(new MicroIdApiResult<MicroIdRoleDetailResponse>(HttpStatusCode.OK, MicroIdResponseCodes.Success, "OK", foreignRole));
        // Delete ownership check -> 404 without calling role/delete
        api.Enqueue(new MicroIdApiResult<MicroIdRoleDetailResponse>(HttpStatusCode.OK, MicroIdResponseCodes.Success, "OK", foreignRole));
        // Reactivate ownership check -> empty inactive list for system 1 -> 422 without calling role/reactivate
        api.Enqueue(new MicroIdApiResult<MicroIdListRoleResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdListRoleResponse(1, Array.Empty<MicroIdRoleDetailResponse>(), 0)));

        var service = new MicroIdRoleAdminService(api, Options.Create(CreateOptions(1)), NullLogger<MicroIdRoleAdminService>.Instance);

        var getRes = await service.GetRoleAsync("jwt", 88);
        Assert.False(getRes.Success);
        Assert.Equal(StatusCodes.Status404NotFound, getRes.StatusCode);

        var updRes = await service.UpdateRoleAsync("jwt", 88, new UpdateRoleRequestDto { Codename = "x", Name = "X" });
        Assert.False(updRes.Success);
        Assert.Equal(StatusCodes.Status404NotFound, updRes.StatusCode);
        Assert.Equal("role/get", api.LastEndpoint);

        var delRes = await service.DeactivateRoleAsync("jwt", 88);
        Assert.False(delRes.Success);
        Assert.Equal(StatusCodes.Status404NotFound, delRes.StatusCode);
        Assert.Equal("role/get", api.LastEndpoint);

        var reactRes = await service.ReactivateRoleAsync("jwt", 88);
        Assert.False(reactRes.Success);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, reactRes.StatusCode);
        Assert.Equal("role/list", api.LastEndpoint);
    }

    [Fact]
    public async Task MockRoleAdminService_FullCrudAndUniqueCodename_ShouldSucceed()
    {
        var store = new MockSessionStore();
        store.RegisterSession("tok-admin", "admin");
        var service = new MockRoleAdminService(new MockDataService(), store, NullLogger<MockRoleAdminService>.Instance);

        var created = await service.CreateRoleAsync("tok-admin", new CreateRoleRequestDto
        {
            Codename = "auditor_temp",
            Name = "Auditor Temporal",
            Description = "Rol QA",
            IsAdmin = false
        });
        Assert.True(created.Success);
        Assert.Equal(201, created.StatusCode);
        var roleId = created.Data!.IdRole;

        // Duplicate active codename -> 422
        var dup = await service.CreateRoleAsync("tok-admin", new CreateRoleRequestDto
        {
            Codename = "AUDITOR_TEMP",
            Name = "Otro"
        });
        Assert.False(dup.Success);
        Assert.Equal(422, dup.StatusCode);

        Assert.True((await service.UpdateRoleAsync("tok-admin", roleId, new UpdateRoleRequestDto
        {
            Codename = "auditor_temp",
            Name = "Auditor Editado",
            IsAdmin = true
        })).Success);

        Assert.True((await service.DeactivateRoleAsync("tok-admin", roleId)).Success);
        Assert.True((await service.ReactivateRoleAsync("tok-admin", roleId)).Success);
    }

    // =========================================================================
    // User Providers (Api + Mock) — Auto-link, Anti-BOLA, Self-Deactivate, No Password Logging
    // =========================================================================

    [Fact]
    public async Task MicroIdUserAdminService_CreateUser_ShouldAutoLinkViaSysUsrCreateAndNeverLogPassword()
    {
        var api = new QueueApiClient();
        var now = DateTimeOffset.UtcNow;

        api.Enqueue(new MicroIdApiResult<MicroIdCreateUserResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "Created",
            new MicroIdCreateUserResponse(77, "ext-77", "nuevo.usuario", "A", now)));
        api.Enqueue(new MicroIdApiResult<MicroIdCreateUserSystemResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "Linked",
            new MicroIdCreateUserSystemResponse(501, 1, 77, now, "admin")));

        var logger = new RecordingLogger<MicroIdUserAdminService>();
        var service = new MicroIdUserAdminService(api, Options.Create(CreateOptions(1)), logger);

        const string secretPassword = "TopSecretPassword!2026";
        var result = await service.CreateUserAsync(BuildJwt("admin"), new CreateUserRequestDto
        {
            Username = "nuevo.usuario",
            Password = secretPassword,
            Sysauth = "self",
            Mfa = "NO",
            FirstName = "Nuevo",
            LastName = "Usuario",
            Email = "nuevo.usuario@vogel.local",
            SystemIds = new List<int> { 1 }
        });

        Assert.True(result.Success);
        Assert.Equal(StatusCodes.Status201Created, result.StatusCode);
        Assert.Equal(77, result.Data!.IdUser);
        Assert.Equal(1, result.Data.IdSystem);
        Assert.Equal(501, result.Data.IdUserSystem);
        Assert.Equal(2, api.CallCount);
        Assert.Equal("sysusr/create", api.LastEndpoint);

        Assert.DoesNotContain(logger.Entries, msg => msg.Contains(secretPassword, StringComparison.Ordinal));
    }

    [Fact]
    public async Task MicroIdUserAdminService_AntiBolaAndSelfDeactivation_ShouldBlockAppropriately()
    {
        var api = new QueueApiClient();

        // 1. En sistema satélite, GetUser sin vínculo en /sysusr/get -> 404 sin llamar a /user/get
        api.Enqueue(new MicroIdApiResult<MicroIdUserSystemDetailResponse>(
            HttpStatusCode.UnprocessableEntity,
            MicroIdResponseCodes.InactiveMaster,
            "Not linked",
            null));

        var service = new MicroIdUserAdminService(api, Options.Create(CreateOptions(2, "VOGEL_PORTAL")), NullLogger<MicroIdUserAdminService>.Instance);

        var unlinkedGet = await service.GetUserAsync(BuildJwt("admin"), 999);
        Assert.False(unlinkedGet.Success);
        Assert.Equal(StatusCodes.Status404NotFound, unlinkedGet.StatusCode);
        Assert.Equal(1, api.CallCount);
        Assert.Equal("sysusr/get", api.LastEndpoint);

        // 2. Auto-desasociación del usuario autenticado -> 422 sin llamar a /sysusr/delete
        api.Enqueue(new MicroIdApiResult<MicroIdUserSystemDetailResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdUserSystemDetailResponse(1, 2, 10, DateTimeOffset.UtcNow, "SYSTEM")));
        api.Enqueue(new MicroIdApiResult<UserDetailResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new UserDetailResponse
            {
                IdUser = 10,
                Username = "carlos.gomez",
                FirstName = "Carlos",
                Sysauth = "self",
                Email = "carlos@vogel.local",
                Status = "A"
            }));

        var selfDel = await service.DeactivateUserAsync(BuildJwt("carlos.gomez"), 10);
        Assert.False(selfDel.Success);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, selfDel.StatusCode);
        Assert.Equal("user/get", api.LastEndpoint);

        // 3. Token sin username extraíble -> 401 fail-closed en DeactivateUserAsync
        api.Enqueue(new MicroIdApiResult<MicroIdUserSystemDetailResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdUserSystemDetailResponse(1, 2, 10, DateTimeOffset.UtcNow, "SYSTEM")));
        api.Enqueue(new MicroIdApiResult<UserDetailResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new UserDetailResponse
            {
                IdUser = 10,
                Username = "carlos.gomez",
                FirstName = "Carlos",
                Sysauth = "self",
                Email = "carlos@vogel.local",
                Status = "A"
            }));

        var malformedDel = await service.DeactivateUserAsync("not-a-valid-jwt", 10);
        Assert.False(malformedDel.Success);
        Assert.Equal(StatusCodes.Status401Unauthorized, malformedDel.StatusCode);

        // 4. Anti-BOLA/IDOR en ReactivateUserAsync: usuario de otro sistema no presente en listado inactivo -> 422 sin llamar a /user/reactivate
        api.Enqueue(new MicroIdApiResult<MicroIdListUserResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdListUserResponse(
                Items: [],
                Total: 0)));

        var crossTenantReactivate = await service.ReactivateUserAsync(BuildJwt("admin"), 888);
        Assert.False(crossTenantReactivate.Success);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, crossTenantReactivate.StatusCode);
        Assert.Equal("user/list", api.LastEndpoint);
    }

    [Fact]
    public async Task MockUserAdminService_FullCrudSelfDeactivateProtectionAndNoPasswordLogging_ShouldSucceed()
    {
        var store = new MockSessionStore();
        store.RegisterSession("tok-admin", "admin");
        var logger = new RecordingLogger<MockUserAdminService>();
        var service = new MockUserAdminService(new MockDataService(), store, logger);

        // Auto-inactivación de 'admin' (IdUser = 1 en semilla Mock) -> 422
        var selfDel = await service.DeactivateUserAsync("tok-admin", 1);
        Assert.False(selfDel.Success);
        Assert.Equal(422, selfDel.StatusCode);

        // Token no registrado en MockSessionStore -> 401 fail-closed en DeactivateUserAsync
        var unknownSessionDel = await service.DeactivateUserAsync("tok-desconocido", 2);
        Assert.False(unknownSessionDel.Success);
        Assert.Equal(StatusCodes.Status401Unauthorized, unknownSessionDel.StatusCode);

        // Avatar con esquema peligroso -> 400
        var unsafeAvatarUser = await service.CreateUserAsync("tok-admin", new CreateUserRequestDto
        {
            Username = "xss.avatar.user",
            Password = "SafePassword2026*",
            Sysauth = "self",
            Mfa = "NO",
            FirstName = "XSS",
            Email = "xss@vogel.local",
            Avatar = "javascript:alert(1)"
        });
        Assert.False(unsafeAvatarUser.Success);
        Assert.Equal(StatusCodes.Status400BadRequest, unsafeAvatarUser.StatusCode);

        // Crear usuario nuevo -> aparece en lista inmediatamente -> editar -> inactivar -> reactivar
        const string mockSecret = "ClaveUltraSecreta#99";
        var created = await service.CreateUserAsync("tok-admin", new CreateUserRequestDto
        {
            Username = "mock.qa.user",
            Password = mockSecret,
            Sysauth = "self",
            Mfa = "EMAIL",
            FirstName = "Mock",
            LastName = "QA",
            Email = "mock.qa@vogel.local",
            SystemIds = new List<int> { 1 }
        });
        Assert.True(created.Success);
        var newId = created.Data!.IdUser;

        var list = await service.ListUsersAsync("tok-admin", "A", "self", "mock.qa.user");
        Assert.Single(list.Data!.Items);

        Assert.True((await service.UpdateUserAsync("tok-admin", newId, new UpdateUserRequestDto
        {
            Sysauth = "self",
            Mfa = "TOTP",
            FirstName = "Mock Editado",
            Email = "mock.qa@vogel.local"
        })).Success);

        var disassociated = await service.DeactivateUserAsync("tok-admin", newId);
        Assert.True(disassociated.Success);
        Assert.Equal("A", disassociated.Data!.Status);
        Assert.False(disassociated.Data.IdpDisabled);

        // El usuario inactivo semilla (IdUser = 8) puede reactivarse en el sistema actual
        Assert.True((await service.ReactivateUserAsync("tok-admin", 8)).Success);

        Assert.DoesNotContain(logger.Entries, msg => msg.Contains(mockSecret, StringComparison.Ordinal));
    }

    private sealed class QueueApiClient : IMicroIdApiClient
    {
        private readonly Queue<object> _queue = new();
        public int CallCount { get; private set; }
        public string? LastEndpoint { get; private set; }

        public void Enqueue<T>(MicroIdApiResult<T> item) => _queue.Enqueue(item);

        public Task<MicroIdApiResult<TResponse>> PostAsync<TRequest, TResponse>(
            string endpoint,
            TRequest payload,
            string? bearerToken = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastEndpoint = endpoint;
            return Task.FromResult((MicroIdApiResult<TResponse>)_queue.Dequeue());
        }
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(formatter(state, exception));
        }
    }
}
