using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vogel.Server.Configuration;
using Vogel.Server.Controllers;
using Vogel.Server.Services;
using Vogel.Server.Services.MicroId;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Services;

namespace Vogel.Tests;

/// <summary>
/// Pruebas unitarias de Fase 6 para Administración de Usuarios Multi-Sistema (AdmUser):
/// búsqueda predictiva global (máx. 5, activos/inactivos), matrícula/reactivación con confirmación 409,
/// desasociación lógica sin inactivar globalmente, sincronización de sistemas con anti-self-lockout
/// y doble barrera MICROID en UsersController / ISystemAdminAuthorizationService.
/// </summary>
public class AdmUserMultisystemTests
{
    [Fact]
    public async Task MockUserAdminService_SearchGlobalUsers_ShouldReturnMax5IncludingInactive()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        sessionStore.RegisterSession("tok-admin", "admin");
        var service = new MockUserAdminService(mockData, sessionStore, NullLogger<MockUserAdminService>.Instance);

        var allResult = await service.SearchGlobalUsersAsync("tok-admin", "a");
        Assert.True(allResult.Success);
        Assert.NotNull(allResult.Data);
        Assert.InRange(allResult.Data!.Items.Count, 1, 5);

        // Verificar que se puede encontrar el usuario inactivo semilla
        var inactiveResult = await service.SearchGlobalUsersAsync("tok-admin", "inact");
        Assert.True(inactiveResult.Success);
        Assert.NotNull(inactiveResult.Data);
        Assert.Contains(inactiveResult.Data!.Items, u => string.Equals(u.Status, "I", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MockUserAdminService_EnrollExistingInactiveUser_ShouldRequireConfirmation409ThenReactivateAndAssociate()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        sessionStore.RegisterSession("tok-admin", "admin");
        var service = new MockUserAdminService(mockData, sessionStore, NullLogger<MockUserAdminService>.Instance);

        var search = await service.SearchGlobalUsersAsync("tok-admin", "inact");
        var inactiveUser = Assert.Single(search.Data!.Items, u => string.Equals(u.Status, "I", StringComparison.OrdinalIgnoreCase));

        var requestWithoutConfirm = new EnrollExistingUserRequestDto
        {
            FirstName = inactiveUser.FirstName,
            LastName = inactiveUser.LastName,
            Email = inactiveUser.Email,
            Alias = inactiveUser.Alias,
            Sysauth = inactiveUser.Sysauth,
            Mfa = inactiveUser.Mfa,
            ConfirmReactivate = false
        };

        var conflict = await service.EnrollExistingUserAsync("tok-admin", inactiveUser.IdUser, requestWithoutConfirm);
        Assert.False(conflict.Success);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        Assert.Contains("Este usuario estaba desactivado previamente", conflict.Error?.Message ?? string.Empty);

        requestWithoutConfirm.ConfirmReactivate = true;
        var enrolled = await service.EnrollExistingUserAsync("tok-admin", inactiveUser.IdUser, requestWithoutConfirm);
        Assert.True(enrolled.Success);
        Assert.NotNull(enrolled.Data);
        Assert.True(enrolled.Data!.Reactivated);
        Assert.Equal("A", enrolled.Data.Status);
    }

    [Fact]
    public async Task MockUserAdminService_DeactivateUser_ShouldDisassociateOnlyWithoutGlobalInactivation()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        sessionStore.RegisterSession("tok-admin", "admin");
        var service = new MockUserAdminService(mockData, sessionStore, NullLogger<MockUserAdminService>.Instance);

        var created = await service.CreateUserAsync("tok-admin", new CreateUserRequestDto
        {
            Username = "multisys.disassoc",
            Password = "UserPass2026*",
            Sysauth = "self",
            Mfa = "NO",
            FirstName = "Multi",
            LastName = "System",
            Email = "multisys.disassoc@vogel.test",
            SystemIds = new List<int> { 1 }
        });
        Assert.True(created.Success);
        var idUser = created.Data!.IdUser;

        // Asociar también a sistema 2
        var sync = await service.SyncUserSystemsAsync("tok-admin", idUser, new SyncUserSystemsRequestDto
        {
            AssociateSystemIds = new List<int> { 2 }
        });
        Assert.True(sync.Success);

        // Desasociar del sistema actual (1)
        var disassoc = await service.DeactivateUserAsync("tok-admin", idUser, new DeactivateUserRequestDto
        {
            DelDescription = "Desasociación de prueba"
        });
        Assert.True(disassoc.Success);
        Assert.Equal("A", disassoc.Data!.Status);
        Assert.False(disassoc.Data.IdpDisabled);

        // Debe seguir activo globalmente (visible en búsqueda global con Status = 'A') y asociado al sistema 2
        var search = await service.SearchGlobalUsersAsync("tok-admin", "multisys.disassoc");
        var found = Assert.Single(search.Data!.Items);
        Assert.Equal("A", found.Status);

        var systems = await service.GetUserSystemsAsync("tok-admin", idUser);
        Assert.True(systems.Success);
        Assert.DoesNotContain(systems.Data!.Associated, s => s.IdSystem == 1);
        Assert.Contains(systems.Data.Associated, s => s.IdSystem == 2);
    }

    [Fact]
    public async Task MockUserAdminService_SyncUserSystems_ShouldBlockSelfLockout422()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        sessionStore.RegisterSession("tok-admin", "admin");
        var service = new MockUserAdminService(mockData, sessionStore, NullLogger<MockUserAdminService>.Instance);

        var search = await service.SearchGlobalUsersAsync("tok-admin", "admin");
        var adminUser = search.Data!.Items.First(u => string.Equals(u.Username, "admin", StringComparison.OrdinalIgnoreCase));

        var result = await service.SyncUserSystemsAsync("tok-admin", adminUser.IdUser, new SyncUserSystemsRequestDto
        {
            DisassociateSystemIds = new List<int> { 1 }
        });

        Assert.False(result.Success);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, result.StatusCode);
    }

    [Fact]
    public async Task SystemAdminAuth_WhenNotConfiguredAsMicroId_ShouldReject403ForSystemManagementSession()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        sessionStore.RegisterSession("tok-sat", "admin");

        var satelliteAuth = new MockSystemAdminAuthorizationService(
            mockData,
            sessionStore,
            NullLogger<MockSystemAdminAuthorizationService>.Instance,
            configuredSystemId: 2);

        var result = await satelliteAuth.AuthorizeMicroIdSystemManagementSessionAsync("tok-sat");
        Assert.False(result.IsAuthorized);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
    }

    [Fact]
    public async Task UsersController_GetAndSyncSystems_WhenNotMicroIdSystemSession_ShouldReturn403WithoutCallingProvider()
    {
        var provider = new RecordingUserProvider();
        var rbac = new AlwaysAllowPrivilegeAuth();
        var sysAuth = new DenyMicroIdSessionAuth();

        var controller = new UsersController(provider, sysAuth, rbac, NullLogger<UsersController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.ControllerContext.HttpContext.Request.Headers.Authorization = "Bearer valid-tok";

        var getResult = await controller.GetSystems(5);
        var getObj = Assert.IsType<ObjectResult>(getResult);
        Assert.Equal(StatusCodes.Status403Forbidden, getObj.StatusCode);

        var putResult = await controller.SyncSystems(5, new SyncUserSystemsRequestDto
        {
            AssociateSystemIds = new List<int> { 2 }
        });
        var putObj = Assert.IsType<ObjectResult>(putResult);
        Assert.Equal(StatusCodes.Status403Forbidden, putObj.StatusCode);

        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task UsersController_SearchGlobalUsers_WhenTermTooLong_ShouldReturn400()
    {
        var provider = new RecordingUserProvider();
        var rbac = new AlwaysAllowPrivilegeAuth();
        var sysAuth = new AllowAllSystemAuth();

        var controller = new UsersController(provider, sysAuth, rbac, NullLogger<UsersController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.ControllerContext.HttpContext.Request.Headers.Authorization = "Bearer valid-tok";

        var result = await controller.Search(new string('x', 101));
        var obj = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, obj.StatusCode);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task MockUserAdminService_InMicroId_CreateWithoutSystemIds_ShouldNotAssignMicroIdByDefault()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        sessionStore.RegisterSession("tok-admin", "admin");
        var service = new MockUserAdminService(mockData, sessionStore, NullLogger<MockUserAdminService>.Instance);

        var created = await service.CreateUserAsync("tok-admin", new CreateUserRequestDto
        {
            Username = "no.default.microid",
            Password = "UserPass2026*",
            Sysauth = "self",
            Mfa = "NO",
            FirstName = "Sin",
            LastName = "Sistema",
            Email = "no.default.microid@vogel.test",
            SystemIds = null
        });

        Assert.True(created.Success);
        Assert.Equal(0, created.Data!.IdSystem);

        var systems = await service.GetUserSystemsAsync("tok-admin", created.Data.IdUser);
        Assert.True(systems.Success);
        Assert.Empty(systems.Data!.Associated);

        // Y sí debe aparecer en el listado global de MICROID (CA-10)
        var list = await service.ListUsersAsync("tok-admin", status: "A");
        Assert.True(list.Success);
        Assert.Contains(list.Data!.Items, u => u.IdUser == created.Data.IdUser);
    }

    [Fact]
    public async Task MockUserAdminService_InMicroId_CreateWithExplicitSystemIds_ShouldAssignOnlySelectedSystems()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        sessionStore.RegisterSession("tok-admin", "admin");
        var service = new MockUserAdminService(mockData, sessionStore, NullLogger<MockUserAdminService>.Instance);

        var created = await service.CreateUserAsync("tok-admin", new CreateUserRequestDto
        {
            Username = "only.sys23",
            Password = "UserPass2026*",
            Sysauth = "self",
            Mfa = "NO",
            FirstName = "Solo",
            LastName = "Satelites",
            Email = "only.sys23@vogel.test",
            SystemIds = new List<int> { 2, 3 }
        });

        Assert.True(created.Success);
        var systems = await service.GetUserSystemsAsync("tok-admin", created.Data!.IdUser);
        Assert.True(systems.Success);
        Assert.DoesNotContain(systems.Data!.Associated, s => s.IdSystem == 1);
        Assert.Contains(systems.Data.Associated, s => s.IdSystem == 2);
        Assert.Contains(systems.Data.Associated, s => s.IdSystem == 3);
    }

    [Fact]
    public async Task MockUserAdminService_InSatelliteSystem_ShouldIgnoreSystemIdsAndListOnlyOwnSystemUsers()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        sessionStore.RegisterSession("tok-sat", "non_admin_sys_user");
        var service = new MockUserAdminService(
            mockData,
            sessionStore,
            NullLogger<MockUserAdminService>.Instance,
            configuredSystemId: 2,
            configuredSystemCode: "VOGEL_PORTAL");

        var created = await service.CreateUserAsync("tok-sat", new CreateUserRequestDto
        {
            Username = "sat.only.user",
            Password = "UserPass2026*",
            Sysauth = "self",
            Mfa = "NO",
            FirstName = "Satelite",
            LastName = "User",
            Email = "sat.only.user@vogel.test",
            SystemIds = new List<int> { 1, 3 }
        });

        Assert.True(created.Success);
        Assert.Equal(2, created.Data!.IdSystem);

        var systems = await service.GetUserSystemsAsync("tok-sat", created.Data.IdUser);
        Assert.True(systems.Success);
        var onlySys = Assert.Single(systems.Data!.Associated);
        Assert.Equal(2, onlySys.IdSystem);
    }

    private sealed class AlwaysAllowPrivilegeAuth : IPrivilegeAuthorizationService
    {
        public Task<PrivilegeAuthorizationResult> AuthorizeAsync(string token, string privilegeCodename, PrivilegeAction requiredAction, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PrivilegeAuthorizationResult(true, StatusCodes.Status200OK, null));

        public Task<PrivilegeAuthorizationResult> AuthorizeByActionAsync(string token, string moduleAction, PrivilegeAction requiredAction, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PrivilegeAuthorizationResult(true, StatusCodes.Status200OK, null));
    }

    private sealed class DenyMicroIdSessionAuth : ISystemAdminAuthorizationService
    {
        public Task<bool> IsMicroIdSystemAdminAsync(string token, string? username = null, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> IsConfiguredSystemAdminAsync(string token, string? username = null, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<SystemAdminAuthorizationResult> AuthorizeMicroIdSystemAdminAsync(string token, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SystemAdminAuthorizationResult(false, StatusCodes.Status403Forbidden, new BackendErrorDto(403, "Denegado")));
        public Task<SystemAdminAuthorizationResult> AuthorizeConfiguredSystemAdminAsync(string token, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SystemAdminAuthorizationResult(true, StatusCodes.Status200OK, null));
        public Task<SystemAdminAuthorizationResult> AuthorizeMicroIdSystemManagementSessionAsync(string token, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SystemAdminAuthorizationResult(false, StatusCodes.Status403Forbidden, new BackendErrorDto(403, "Exclusivo MICROID")));
        public Task<TargetSystemResolutionResult> AuthorizeAndResolveTargetSystemAsync(string token, int? requestedSystemId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TargetSystemResolutionResult(true, StatusCodes.Status200OK, 2, null));
    }

    private sealed class AllowAllSystemAuth : ISystemAdminAuthorizationService
    {
        public Task<bool> IsMicroIdSystemAdminAsync(string token, string? username = null, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> IsConfiguredSystemAdminAsync(string token, string? username = null, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<SystemAdminAuthorizationResult> AuthorizeMicroIdSystemAdminAsync(string token, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SystemAdminAuthorizationResult(true, StatusCodes.Status200OK, null));
        public Task<SystemAdminAuthorizationResult> AuthorizeConfiguredSystemAdminAsync(string token, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SystemAdminAuthorizationResult(true, StatusCodes.Status200OK, null));
        public Task<SystemAdminAuthorizationResult> AuthorizeMicroIdSystemManagementSessionAsync(string token, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SystemAdminAuthorizationResult(true, StatusCodes.Status200OK, null));
        public Task<TargetSystemResolutionResult> AuthorizeAndResolveTargetSystemAsync(string token, int? requestedSystemId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TargetSystemResolutionResult(true, StatusCodes.Status200OK, 1, null));
    }

    private sealed class RecordingUserProvider : IUserAdminProviderService
    {
        public int Calls { get; private set; }

        public Task<UserAdminListResult> ListUsersAsync(string token, string? status = null, string? sysauth = null, string? search = null, CancellationToken cancellationToken = default, int? targetSystemId = null)
        { Calls++; return Task.FromResult(new UserAdminListResult(true, 200, new UserAdminListResponseDto(), null)); }
        public Task<UserAdminDetailResult> GetUserAsync(string token, int idUser, CancellationToken cancellationToken = default, int? targetSystemId = null)
        { Calls++; return Task.FromResult(new UserAdminDetailResult(true, 200, new UserAdminItemDto(), null)); }
        public Task<CreateUserResult> CreateUserAsync(string token, CreateUserRequestDto request, CancellationToken cancellationToken = default, int? targetSystemId = null)
        { Calls++; return Task.FromResult(new CreateUserResult(true, 201, new CreateUserResponseDto(), null)); }
        public Task<UpdateUserResult> UpdateUserAsync(string token, int idUser, UpdateUserRequestDto request, CancellationToken cancellationToken = default, int? targetSystemId = null)
        { Calls++; return Task.FromResult(new UpdateUserResult(true, 200, new UpdateUserResponseDto(), null)); }
        public Task<DeactivateUserResult> DeactivateUserAsync(string token, int idUser, DeactivateUserRequestDto? request = null, CancellationToken cancellationToken = default, int? targetSystemId = null)
        { Calls++; return Task.FromResult(new DeactivateUserResult(true, 200, new DeactivateUserResponseDto(), null)); }
        public Task<ReactivateUserResult> ReactivateUserAsync(string token, int idUser, CancellationToken cancellationToken = default, int? targetSystemId = null)
        { Calls++; return Task.FromResult(new ReactivateUserResult(true, 200, new ReactivateUserResponseDto(), null)); }
        public Task<UserAdminSearchResult> SearchGlobalUsersAsync(string token, string term, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult(new UserAdminSearchResult(true, 200, new UserSearchResponseDto(), null)); }
        public Task<UserAdminEnrollResult> EnrollExistingUserAsync(string token, int idUser, EnrollExistingUserRequestDto request, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult(new UserAdminEnrollResult(true, 200, new EnrollExistingUserResponseDto(), null)); }
        public Task<UserAdminSystemsResult> GetUserSystemsAsync(string token, int idUser, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult(new UserAdminSystemsResult(true, 200, new UserSystemsResponseDto(), null)); }
        public Task<UserAdminSyncSystemsResult> SyncUserSystemsAsync(string token, int idUser, SyncUserSystemsRequestDto request, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult(new UserAdminSyncSystemsResult(true, 200, new SyncUserSystemsResponseDto(), null)); }
        public Task<UserAdminAssignableRolesResult> ListAssignableRolesAsync(string token, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult(new UserAdminAssignableRolesResult(true, 200, new List<UserRoleAssignmentItemDto>(), null)); }
        public Task<UserAdminRolesResult> GetUserRolesAsync(string token, int idUser, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult(new UserAdminRolesResult(true, 200, new UserRolesResponseDto { IdUser = idUser }, null)); }
        public Task<UserAdminSyncRolesResult> SyncUserRolesAsync(string token, int idUser, SyncUserRolesRequestDto request, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult(new UserAdminSyncRolesResult(true, 200, new SyncUserRolesResponseDto { IdUser = idUser }, null)); }
    }
}
