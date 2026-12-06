using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vogel.Server.Configuration;
using Vogel.Server.Controllers;
using Vogel.Server.Models.MicroId;
using Vogel.Server.Services;
using Vogel.Server.Services.MicroId;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Services;

namespace Vogel.Tests;

/// <summary>
/// Pruebas unitarias de Fase 5 (T5.1 y T5.3) para asignación de roles a usuarios
/// en UsersController, MicroIdUserAdminService, MockUserAdminService y MockDataService.
/// </summary>
public class AdmUserRolesControllerAndProviderTests
{
    // =========================================================================
    // UsersController RBAC & Validation
    // =========================================================================

    [Fact]
    public async Task UsersController_RolesEndpoints_WithoutToken_ShouldReturn401()
    {
        var provider = new RecordingUserRolesProvider();
        var controller = CreateUsersController(provider, StubSysAdmin.Allow(), StubPrivAuth.Allow(), token: null);

        Assert.IsType<UnauthorizedObjectResult>(await controller.ListAssignableRoles());
        Assert.IsType<UnauthorizedObjectResult>(await controller.GetRoles(1));
        Assert.IsType<UnauthorizedObjectResult>(await controller.SyncRoles(1, new SyncUserRolesRequestDto { AssociateRoleIds = [2] }));
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task UsersController_RolesEndpoints_WhenNotSystemAdmin_ShouldReturn403()
    {
        var provider = new RecordingUserRolesProvider();
        var controller = CreateUsersController(provider, StubSysAdmin.Deny(), StubPrivAuth.Allow());

        AssertStatus(403, await controller.ListAssignableRoles());
        AssertStatus(403, await controller.GetRoles(1));
        AssertStatus(403, await controller.SyncRoles(1, new SyncUserRolesRequestDto { AssociateRoleIds = [2] }));
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task UsersController_RolesEndpoints_WhenOnlyReadPermission_ShouldReturn403()
    {
        var provider = new RecordingUserRolesProvider();
        var controller = CreateUsersController(provider, StubSysAdmin.Allow(), StubPrivAuth.AllowOnly(PrivilegeAction.Read));

        AssertStatus(403, await controller.ListAssignableRoles());
        AssertStatus(403, await controller.GetRoles(1));
        AssertStatus(403, await controller.SyncRoles(1, new SyncUserRolesRequestDto { AssociateRoleIds = [2] }));
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task UsersController_WhenCreatePermissionOnly_ShouldAllowAssignableAndInitialSyncWithoutDisassociations()
    {
        var provider = new RecordingUserRolesProvider();
        var controller = CreateUsersController(provider, StubSysAdmin.Allow(), StubPrivAuth.AllowOnly(PrivilegeAction.Create));

        AssertStatus(200, await controller.ListAssignableRoles());
        AssertStatus(403, await controller.GetRoles(1));
        AssertStatus(200, await controller.SyncRoles(1, new SyncUserRolesRequestDto { AssociateRoleIds = [2, 3] }));
        AssertStatus(403, await controller.SyncRoles(1, new SyncUserRolesRequestDto { DisassociateRoleIds = [2] }));
        Assert.Equal(2, provider.Calls);
    }

    [Fact]
    public async Task UsersController_WhenModifyPermission_ShouldAllowAllThreeEndpointsAndValidatePayload()
    {
        var provider = new RecordingUserRolesProvider();
        var controller = CreateUsersController(provider, StubSysAdmin.Allow(), StubPrivAuth.AllowOnly(PrivilegeAction.Modify));

        AssertStatus(200, await controller.ListAssignableRoles());
        AssertStatus(200, await controller.GetRoles(5));
        AssertStatus(200, await controller.SyncRoles(5, new SyncUserRolesRequestDto
        {
            AssociateRoleIds = [2],
            DisassociateRoleIds = [3]
        }));

        AssertStatus(400, await controller.GetRoles(0));
        AssertStatus(400, await controller.SyncRoles(0, new SyncUserRolesRequestDto { AssociateRoleIds = [2] }));
        AssertStatus(400, await controller.SyncRoles(5, new SyncUserRolesRequestDto()));
        AssertStatus(400, await controller.SyncRoles(5, new SyncUserRolesRequestDto
        {
            AssociateRoleIds = [2],
            DisassociateRoleIds = [2]
        }));
        Assert.Equal(3, provider.Calls);
    }

    // =========================================================================
    // MicroIdUserAdminService (Api Provider)
    // =========================================================================

    [Fact]
    public async Task MicroIdUserAdminService_ListAssignableRoles_ShouldReturnOnlyActiveRolesOfConfiguredSystem()
    {
        var api = new StubMicroIdApiClient();
        api.Register("role/list", new MicroIdListRoleResponse(
            IdSystem: 1,
            Items:
            [
                new MicroIdRoleDetailResponse(1, 1, "sys_admin", "Administrador", null, "A", true, DateTimeOffset.UtcNow, "seed"),
                new MicroIdRoleDetailResponse(2, 1, "inactive_role", "Inactivo", null, "I", false, DateTimeOffset.UtcNow, "seed"),
                new MicroIdRoleDetailResponse(3, 2, "other_sys", "Otro Sistema", null, "A", false, DateTimeOffset.UtcNow, "seed")
            ],
            Total: 3));

        var sut = CreateMicroIdUserService(api);
        var result = await sut.ListAssignableRolesAsync("jwt-token");

        Assert.True(result.Success);
        Assert.NotNull(result.Data);
        var role = Assert.Single(result.Data!);
        Assert.Equal(1, role.IdRole);
        Assert.Equal("sys_admin", role.Codename);
    }

    [Fact]
    public async Task MicroIdUserAdminService_GetAndSyncUserRoles_ShouldCallMicroIdEndpointsAndMapIncompatibleSysauthTo422()
    {
        var api = new StubMicroIdApiClient();
        api.Register("user/listrole", new MicroIdListUserRolesResponse(
            IdSystem: 1,
            IdUser: 10,
            Items:
            [
                new MicroIdUserRoleItemResponse(100, 1, 1, "sys_admin", "Administrador", null, "A", true, DateTimeOffset.UtcNow, "seed")
            ],
            Total: 1));
        api.Register("user/oplistrole", new MicroIdOpListUserRolesResponse(
            IdSystem: 1,
            IdUser: 10,
            Items:
            [
                new MicroIdRoleDetailResponse(2, 1, "auditor", "Auditor", "Lectura", "A", false, DateTimeOffset.UtcNow, "seed")
            ],
            Total: 1));
        api.Register("user/addrole", new MicroIdAddRoleToUserResponse(1, 10, [2], []));
        api.Register("user/removerole", new MicroIdRemoveRoleFromUserResponse(1, 10, [1]));

        var sut = CreateMicroIdUserService(api);

        var getResult = await sut.GetUserRolesAsync("jwt-token", 10);
        Assert.True(getResult.Success);
        Assert.Single(getResult.Data!.Assigned);
        Assert.Single(getResult.Data.Available);

        var syncResult = await sut.SyncUserRolesAsync("jwt-token", 10, new SyncUserRolesRequestDto
        {
            AssociateRoleIds = [2],
            DisassociateRoleIds = [1]
        });

        Assert.True(syncResult.Success);
        Assert.Equal(1, syncResult.Data!.AddedCount);
        Assert.Equal(1, syncResult.Data.RemovedCount);
        Assert.Contains("user/addrole", api.CalledEndpoints);
        Assert.Contains("user/removerole", api.CalledEndpoints);

        api.RegisterError("user/addrole", HttpStatusCode.UnprocessableEntity, MicroIdResponseCodes.IncompatibleSysauth, "sysauth incompatible");
        var failResult = await sut.SyncUserRolesAsync("jwt-token", 10, new SyncUserRolesRequestDto { AssociateRoleIds = [2] });
        Assert.False(failResult.Success);
        Assert.Equal(422, failResult.StatusCode);
    }

    // =========================================================================
    // MockUserAdminService + MockDataService
    // =========================================================================

    [Fact]
    public async Task MockUserAdminService_SyncUserRoles_ShouldPersistInMemoryAndValidateSysauthCompatibility()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        var sut = new MockUserAdminService(mockData, sessionStore, NullLogger<MockUserAdminService>.Instance, configuredSystemId: 1, configuredSystemCode: "MICROID");

        var assignable = await sut.ListAssignableRolesAsync("mock-token");
        Assert.True(assignable.Success);
        Assert.True(assignable.Data!.Count >= 2);

        // Usuario 2 ("operator", self) compatible con sistema 1
        var before = await sut.GetUserRolesAsync("mock-token", 2);
        Assert.True(before.Success);

        var roleToAssign = before.Data!.Available.First().IdRole;
        var sync = await sut.SyncUserRolesAsync("mock-token", 2, new SyncUserRolesRequestDto
        {
            AssociateRoleIds = [roleToAssign]
        });

        Assert.True(sync.Success);
        Assert.Contains(sync.Data!.Assigned, r => r.IdRole == roleToAssign);

        // Usuario 3 ("sso_user", OIDC) no compatible con sistema 1 (solo self, LDAP) -> 422
        var incompatible = await sut.SyncUserRolesAsync("mock-token", 3, new SyncUserRolesRequestDto
        {
            AssociateRoleIds = [roleToAssign]
        });

        Assert.False(incompatible.Success);
        Assert.Equal(422, incompatible.StatusCode);
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static UsersController CreateUsersController(
        IUserAdminProviderService provider,
        ISystemAdminAuthorizationService sysAdmin,
        IPrivilegeAuthorizationService privAuth,
        string? token = "valid-token")
    {
        var controller = new UsersController(provider, sysAdmin, privAuth, NullLogger<UsersController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        if (!string.IsNullOrWhiteSpace(token))
        {
            controller.ControllerContext.HttpContext.Request.Headers.Authorization = $"Bearer {token}";
        }

        return controller;
    }

    private static MicroIdUserAdminService CreateMicroIdUserService(IMicroIdApiClient api)
    {
        var options = Options.Create(new MicroIdOptions
        {
            BaseUrl = "http://localhost:8021",
            SystemId = "VOGEL",
            SystemNumericId = 1
        });
        return new MicroIdUserAdminService(api, options, NullLogger<MicroIdUserAdminService>.Instance);
    }

    private static void AssertStatus(int expected, IActionResult result)
    {
        var status = result switch
        {
            ObjectResult obj => obj.StatusCode,
            StatusCodeResult sc => sc.StatusCode,
            _ => null
        };
        Assert.Equal(expected, status);
    }

    private sealed class StubSysAdmin : ISystemAdminAuthorizationService
    {
        private readonly bool _allow;
        private StubSysAdmin(bool allow) => _allow = allow;
        public static StubSysAdmin Allow() => new(true);
        public static StubSysAdmin Deny() => new(false);

        public Task<bool> IsMicroIdSystemAdminAsync(string token, string? username = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(_allow);

        public Task<bool> IsConfiguredSystemAdminAsync(string token, string? username = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(_allow);

        public Task<SystemAdminAuthorizationResult> AuthorizeConfiguredSystemAdminAsync(string token, CancellationToken cancellationToken = default) =>
            Task.FromResult(_allow
                ? new SystemAdminAuthorizationResult(true, 200, null)
                : new SystemAdminAuthorizationResult(false, 403, new BackendErrorDto(403, "Solo admin.")));

        public Task<SystemAdminAuthorizationResult> AuthorizeMicroIdSystemAdminAsync(string token, CancellationToken cancellationToken = default) =>
            AuthorizeConfiguredSystemAdminAsync(token, cancellationToken);

        public Task<TargetSystemResolutionResult> AuthorizeAndResolveTargetSystemAsync(string token, int? requestedSystemId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(_allow
                ? new TargetSystemResolutionResult(true, 200, requestedSystemId ?? 1, null)
                : new TargetSystemResolutionResult(false, 403, null, new BackendErrorDto(403, "Solo admin.")));
    }

    private sealed class StubPrivAuth : IPrivilegeAuthorizationService
    {
        private readonly HashSet<PrivilegeAction> _allowed;
        private StubPrivAuth(params PrivilegeAction[] allowed) => _allowed = [.. allowed];
        public static StubPrivAuth Allow() => new(PrivilegeAction.Read, PrivilegeAction.Create, PrivilegeAction.Modify, PrivilegeAction.Delete);
        public static StubPrivAuth AllowOnly(params PrivilegeAction[] actions) => new(actions);

        public Task<PrivilegeAuthorizationResult> AuthorizeAsync(string token, string privilegeCodename, PrivilegeAction requiredAction, CancellationToken cancellationToken = default) =>
            AuthorizeByActionAsync(token, privilegeCodename, requiredAction, cancellationToken);

        public Task<PrivilegeAuthorizationResult> AuthorizeByActionAsync(string token, string action, PrivilegeAction requiredAccess, CancellationToken cancellationToken = default) =>
            Task.FromResult(_allowed.Contains(requiredAccess)
                ? new PrivilegeAuthorizationResult(true, 200, null)
                : new PrivilegeAuthorizationResult(false, 403, new BackendErrorDto(403, "Sin permiso.")));
    }

    private sealed class RecordingUserRolesProvider : IUserAdminProviderService
    {
        public int Calls { get; private set; }
        public Task<UserAdminAssignableRolesResult> ListAssignableRolesAsync(string token, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult(new UserAdminAssignableRolesResult(true, 200, [], null)); }
        public Task<UserAdminRolesResult> GetUserRolesAsync(string token, int idUser, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult(new UserAdminRolesResult(true, 200, new UserRolesResponseDto { IdUser = idUser, IdSystem = 1 }, null)); }
        public Task<UserAdminSyncRolesResult> SyncUserRolesAsync(string token, int idUser, SyncUserRolesRequestDto request, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult(new UserAdminSyncRolesResult(true, 200, new SyncUserRolesResponseDto { IdUser = idUser, IdSystem = 1 }, null)); }

        public Task<UserAdminListResult> ListUsersAsync(string token, string? status = null, string? sysauth = null, string? search = null, CancellationToken cancellationToken = default, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<UserAdminDetailResult> GetUserAsync(string token, int idUser, CancellationToken cancellationToken = default, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<CreateUserResult> CreateUserAsync(string token, CreateUserRequestDto request, CancellationToken cancellationToken = default, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<UpdateUserResult> UpdateUserAsync(string token, int idUser, UpdateUserRequestDto request, CancellationToken cancellationToken = default, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<DeactivateUserResult> DeactivateUserAsync(string token, int idUser, DeactivateUserRequestDto? request = null, CancellationToken cancellationToken = default, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<ReactivateUserResult> ReactivateUserAsync(string token, int idUser, CancellationToken cancellationToken = default, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<UserAdminSearchResult> SearchGlobalUsersAsync(string token, string term, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserAdminEnrollResult> EnrollExistingUserAsync(string token, int idUser, EnrollExistingUserRequestDto request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserAdminSystemsResult> GetUserSystemsAsync(string token, int idUser, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserAdminSyncSystemsResult> SyncUserSystemsAsync(string token, int idUser, SyncUserSystemsRequestDto request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubMicroIdApiClient : IMicroIdApiClient
    {
        private readonly Dictionary<string, object> _responses = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (HttpStatusCode Status, string Code, string Message)> _errors = new(StringComparer.OrdinalIgnoreCase);
        public List<string> CalledEndpoints { get; } = new();

        public void Register<TResponse>(string endpoint, TResponse response) => _responses[endpoint] = response!;
        public void RegisterError(string endpoint, HttpStatusCode status, string code, string message) => _errors[endpoint] = (status, code, message);

        public Task<MicroIdApiResult<TResponse>> PostAsync<TRequest, TResponse>(
            string endpoint,
            TRequest payload,
            string? bearerToken = null,
            CancellationToken cancellationToken = default)
        {
            CalledEndpoints.Add(endpoint);
            if (_errors.TryGetValue(endpoint, out var err))
            {
                return Task.FromResult(new MicroIdApiResult<TResponse>(err.Status, err.Code, err.Message, default));
            }

            if (_responses.TryGetValue(endpoint, out var obj) && obj is TResponse typed)
            {
                return Task.FromResult(new MicroIdApiResult<TResponse>(HttpStatusCode.OK, "SUCCESS", "OK", typed));
            }

            return Task.FromResult(new MicroIdApiResult<TResponse>(HttpStatusCode.NotFound, "ERR_NOT_FOUND", "Not mocked", default));
        }
    }
}
