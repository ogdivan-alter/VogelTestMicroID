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
/// Pruebas unitarias de Fase 5 (T5.2 y T5.3) para asignación de privilegios y jerarquía
/// en RolesController, MicroIdRoleAdminService, MockRoleAdminService y MockDataService.
/// </summary>
public class AdmRolePrivilegesControllerAndProviderTests
{
    // =========================================================================
    // RolesController RBAC, Multi-System & Reparent Privilege Check
    // =========================================================================

    [Fact]
    public async Task RolesController_PrivilegesEndpoints_WithoutToken_ShouldReturn401()
    {
        var provider = new RecordingRolePrivilegesProvider();
        var controller = CreateRolesController(provider, StubSysAdmin.Allow(), StubPrivAuth.AllowAll(), token: null);

        Assert.IsType<UnauthorizedObjectResult>(await controller.GetPrivileges(1));
        Assert.IsType<UnauthorizedObjectResult>(await controller.SyncPrivileges(1, new SyncRolePrivilegesRequestDto { RemovePrivilegeIds = [10] }));
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task RolesController_PrivilegesEndpoints_WhenOnlyReadPermission_ShouldReturn403()
    {
        var provider = new RecordingRolePrivilegesProvider();
        var privAuth = new StubPrivAuth(("/admsec/role", PrivilegeAction.Read));
        var controller = CreateRolesController(provider, StubSysAdmin.Allow(), privAuth);

        AssertStatus(403, await controller.GetPrivileges(1));
        AssertStatus(403, await controller.SyncPrivileges(1, new SyncRolePrivilegesRequestDto { RemovePrivilegeIds = [10] }));
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task RolesController_SyncPrivileges_WithReparentChanges_WithoutPrivModifyPermission_ShouldReturn403()
    {
        var provider = new RecordingRolePrivilegesProvider();
        // Tiene Modify en /admsec/role pero NO en /admsec/priv
        var privAuth = new StubPrivAuth(("/admsec/role", PrivilegeAction.Modify));
        var controller = CreateRolesController(provider, StubSysAdmin.Allow(), privAuth);

        // Sin ReparentChanges -> 200 OK
        AssertStatus(200, await controller.SyncPrivileges(1, new SyncRolePrivilegesRequestDto
        {
            AddPrivileges = [new RolePrivilegeMutationItemDto { IdPrivilege = 10, Access = PrivilegeAccessDto.DefaultAssociated() }]
        }));

        // Con ReparentChanges -> 403 Forbidden fail-closed
        AssertStatus(403, await controller.SyncPrivileges(1, new SyncRolePrivilegesRequestDto
        {
            ReparentChanges = [new PrivilegeReparentItemDto { IdPrivilege = 10, NewIdParent = 0 }]
        }));

        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public async Task RolesController_SyncPrivileges_WithReparentChanges_AndPrivModifyPermission_ShouldReturn200AndForwardTargetSystem()
    {
        var provider = new RecordingRolePrivilegesProvider();
        var privAuth = new StubPrivAuth(
            ("/admsec/role", PrivilegeAction.Modify),
            ("/admsec/priv", PrivilegeAction.Modify));
        var controller = CreateRolesController(provider, StubSysAdmin.Allow(), privAuth);

        var result = await controller.SyncPrivileges(
            id: 4,
            new SyncRolePrivilegesRequestDto
            {
                ReparentChanges = [new PrivilegeReparentItemDto { IdPrivilege = 10, NewIdParent = 0 }]
            },
            idSystem: 2);

        AssertStatus(200, result);
        Assert.Equal(2, provider.LastTargetSystemId);
        Assert.Equal(1, provider.Calls);
    }

    // =========================================================================
    // MicroIdRoleAdminService (Api Provider)
    // =========================================================================

    [Fact]
    public async Task MicroIdRoleAdminService_GetRolePrivilegesTree_ShouldUnifyAssignedAndAvailableActivePrivileges()
    {
        var api = new StubMicroIdApiClient();
        api.Register("role/get", new MicroIdRoleDetailResponse(1, 1, "sys_admin", "Admin", null, "A", true, DateTimeOffset.UtcNow, "seed"));
        api.Register("role/listpriv", new MicroIdListRolePrivilegesResponse(
            IdSystem: 1,
            IdRole: 1,
            Items:
            [
                new MicroIdRolePrivilegeItemResponse(
                    100, 10, 0, "admsec", "Seguridad", "Seguridad", "/admsec", null, "A",
                    new MicroIdPrivilegeAccess(Create: true, Modify: true, Read: true, Delete: true),
                    DateTimeOffset.UtcNow, "seed")
            ],
            Total: 1));
        api.Register("role/oplistpriv", new MicroIdOpListRolePrivilegesResponse(
            IdSystem: 1,
            IdRole: 1,
            Items:
            [
                new MicroIdPrivilegeDetailResponse(11, 1, 10, "adm_user", "Seguridad", "Usuarios", "/admsec/user", null, "A", DateTimeOffset.UtcNow, "seed"),
                new MicroIdPrivilegeDetailResponse(12, 1, 999, "orphan", "Seguridad", "Huérfano", "/admsec/orphan", null, "A", DateTimeOffset.UtcNow, "seed")
            ],
            Total: 2));

        var sut = CreateMicroIdRoleService(api);
        var result = await sut.GetRolePrivilegesTreeAsync("jwt-token", 1);

        Assert.True(result.Success);
        Assert.Equal(3, result.Data!.Items.Count);
        var assigned = result.Data.Items.Single(i => i.IdPrivilege == 10);
        Assert.True(assigned.IsAssigned);
        Assert.True(assigned.Access.Read);
        Assert.True(assigned.Access.Create);

        var available = result.Data.Items.Single(i => i.IdPrivilege == 11);
        Assert.False(available.IsAssigned);
        Assert.False(available.Access.Read);
    }

    [Fact]
    public async Task MicroIdRoleAdminService_SyncRolePrivileges_WhenCircularReparent_ShouldReturn422WithoutCallingPrivUpdate()
    {
        var api = new StubMicroIdApiClient();
        api.Register("role/get", new MicroIdRoleDetailResponse(1, 1, "sys_admin", "Admin", null, "A", true, DateTimeOffset.UtcNow, "seed"));
        api.Register("role/listpriv", new MicroIdListRolePrivilegesResponse(
            1, 1,
            [new MicroIdRolePrivilegeItemResponse(100, 10, 0, "root", "Seg", "Root", "/r", null, "A", new MicroIdPrivilegeAccess(Read: true), DateTimeOffset.UtcNow, "seed")],
            1));
        api.Register("role/oplistpriv", new MicroIdOpListRolePrivilegesResponse(
            1, 1,
            [new MicroIdPrivilegeDetailResponse(11, 1, 10, "child", "Seg", "Child", "/c", null, "A", DateTimeOffset.UtcNow, "seed")],
            1));

        var sut = CreateMicroIdRoleService(api);
        // Mover el padre (10) dentro de su hijo (11) -> ciclo!
        var result = await sut.SyncRolePrivilegesAsync("jwt-token", 1, new SyncRolePrivilegesRequestDto
        {
            ReparentChanges = [new PrivilegeReparentItemDto { IdPrivilege = 10, NewIdParent = 11 }]
        });

        Assert.False(result.Success);
        Assert.Equal(422, result.StatusCode);
        Assert.DoesNotContain("priv/update", api.CalledEndpoints);
    }

    [Fact]
    public async Task MicroIdRoleAdminService_SyncRolePrivileges_ShouldOrchestrateAllFourEndpointsInOrder()
    {
        var api = new StubMicroIdApiClient();
        api.Register("role/get", new MicroIdRoleDetailResponse(1, 1, "sys_admin", "Admin", null, "A", true, DateTimeOffset.UtcNow, "seed"));
        api.Register("role/listpriv", new MicroIdListRolePrivilegesResponse(
            1, 1,
            [new MicroIdRolePrivilegeItemResponse(100, 10, 0, "root", "Seg", "Root", "/r", null, "A", new MicroIdPrivilegeAccess(Read: true), DateTimeOffset.UtcNow, "seed")],
            1));
        api.Register("role/oplistpriv", new MicroIdOpListRolePrivilegesResponse(
            1, 1,
            [new MicroIdPrivilegeDetailResponse(11, 1, 10, "child", "Seg", "Child", "/c", null, "A", DateTimeOffset.UtcNow, "seed")],
            1));
        api.Register("priv/update", new MicroIdUpdatePrivilegeResponse(11, true, DateTimeOffset.UtcNow));
        api.Register("role/remove", new MicroIdRemovePrivilegeFromRoleResponse(1, [10]));
        api.Register("role/add", new MicroIdAddPrivilegeToRoleResponse(1, [11], []));
        api.Register("role/updatepriv", new MicroIdUpdatePrivilegeOfRoleResponse(1, 1, [11], 1));

        var sut = CreateMicroIdRoleService(api);
        var result = await sut.SyncRolePrivilegesAsync("jwt-token", 1, new SyncRolePrivilegesRequestDto
        {
            ReparentChanges = [new PrivilegeReparentItemDto { IdPrivilege = 11, NewIdParent = 0 }],
            RemovePrivilegeIds = [10],
            AddPrivileges = [new RolePrivilegeMutationItemDto { IdPrivilege = 11, Access = PrivilegeAccessDto.DefaultAssociated() }],
            UpdatePrivileges = [new RolePrivilegeMutationItemDto { IdPrivilege = 11, Access = new PrivilegeAccessDto { Read = true, Approve = true } }]
        });

        Assert.True(result.Success);
        Assert.Equal(1, result.Data!.ReparentedCount);
        Assert.Equal(1, result.Data.RemovedCount);
        Assert.Equal(1, result.Data.AddedCount);
        Assert.Equal(1, result.Data.UpdatedCount);

        var idxPrivUpdate = api.CalledEndpoints.IndexOf("priv/update");
        var idxRemove = api.CalledEndpoints.IndexOf("role/remove");
        var idxAdd = api.CalledEndpoints.IndexOf("role/add");
        var idxUpdatePriv = api.CalledEndpoints.IndexOf("role/updatepriv");

        Assert.True(idxPrivUpdate >= 0 && idxPrivUpdate < idxRemove);
        Assert.True(idxRemove < idxAdd);
        Assert.True(idxAdd < idxUpdatePriv);
    }

    // =========================================================================
    // MockRoleAdminService + MockDataService
    // =========================================================================

    [Fact]
    public async Task MockRoleAdminService_ShouldExposeOrphanNodeExcludeInactiveAndPersistMutationsAndCycleGuard()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        var sut = new MockRoleAdminService(mockData, sessionStore, NullLogger<MockRoleAdminService>.Instance);

        var tree = await sut.GetRolePrivilegesTreeAsync("mock-token", 1, targetSystemId: 1);
        Assert.True(tree.Success);
        // Privilegio inactivo 299 NO debe aparecer; huérfano activo 300 SÍ debe aparecer
        Assert.DoesNotContain(tree.Data!.Items, p => p.IdPrivilege == 299);
        Assert.Contains(tree.Data.Items, p => p.IdPrivilege == 300 && p.IdParent == 299);

        // Asociar 300 con Read=true, y moverlo a raíz (0)
        var sync = await sut.SyncRolePrivilegesAsync("mock-token", 1, new SyncRolePrivilegesRequestDto
        {
            AddPrivileges = [new RolePrivilegeMutationItemDto { IdPrivilege = 300, Access = PrivilegeAccessDto.DefaultAssociated() }],
            ReparentChanges = [new PrivilegeReparentItemDto { IdPrivilege = 300, NewIdParent = 0 }]
        }, targetSystemId: 1);

        Assert.True(sync.Success);
        var updatedNode = sync.Data!.Items.Single(p => p.IdPrivilege == 300);
        Assert.True(updatedNode.IsAssigned);
        Assert.True(updatedNode.Access.Read);
        Assert.Equal(0, updatedNode.IdParent);

        // Ciclo: intentar mover padre 100 dentro de su hijo 101 -> 422
        var cycle = await sut.SyncRolePrivilegesAsync("mock-token", 1, new SyncRolePrivilegesRequestDto
        {
            ReparentChanges = [new PrivilegeReparentItemDto { IdPrivilege = 100, NewIdParent = 101 }]
        }, targetSystemId: 1);

        Assert.False(cycle.Success);
        Assert.Equal(422, cycle.StatusCode);
    }

    [Fact]
    public async Task RolesController_SyncPrivileges_WithSortOrderChanges_WithoutPrivModifyPermission_ShouldReturn403()
    {
        var provider = new RecordingRolePrivilegesProvider();
        var privAuth = new StubPrivAuth(("/admsec/role", PrivilegeAction.Modify));
        var controller = CreateRolesController(provider, StubSysAdmin.Allow(), privAuth);

        AssertStatus(403, await controller.SyncPrivileges(1, new SyncRolePrivilegesRequestDto
        {
            SortOrderChanges = [new PrivilegeSortOrderItemDto { IdPrivilege = 10, NewSortOrder = 2 }]
        }));
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task MicroIdRoleAdminService_SortOrder_ShouldMapOrderValidateAndMergeWithReparent()
    {
        var api = new StubMicroIdApiClient();
        api.Register("role/get", new MicroIdRoleDetailResponse(1, 1, "sys_admin", "Admin", null, "A", true, DateTimeOffset.UtcNow, "seed"));
        api.Register("role/listpriv", new MicroIdListRolePrivilegesResponse(
            1, 1,
            [
                new MicroIdRolePrivilegeItemResponse(100, 10, 0, "second", "Seg", "Segundo", "/s", null, "A", new MicroIdPrivilegeAccess(Read: true), DateTimeOffset.UtcNow, "seed", SortOrder: 2),
                new MicroIdRolePrivilegeItemResponse(101, 11, 0, "first", "Seg", "Primero", "/f", null, "A", new MicroIdPrivilegeAccess(Read: true), DateTimeOffset.UtcNow, "seed", SortOrder: 0)
            ],
            2));
        api.Register("role/oplistpriv", new MicroIdOpListRolePrivilegesResponse(
            1, 1,
            [
                new MicroIdPrivilegeDetailResponse(12, 1, 0, "middle", "Seg", "Medio", "/m", null, "A", DateTimeOffset.UtcNow, "seed", SortOrder: 1)
            ],
            1));
        api.Register("priv/update", new MicroIdUpdatePrivilegeResponse(10, true, DateTimeOffset.UtcNow));

        var sut = CreateMicroIdRoleService(api);

        var tree = await sut.GetRolePrivilegesTreeAsync("jwt-token", 1);
        Assert.True(tree.Success);
        Assert.Equal([11, 12, 10], tree.Data!.Items.Select(i => i.IdPrivilege).ToArray());
        Assert.Equal([0, 1, 2], tree.Data.Items.Select(i => i.SortOrder).ToArray());

        // Validar rechazo de sort_order negativo -> 400
        var invalidSort = await sut.SyncRolePrivilegesAsync("jwt-token", 1, new SyncRolePrivilegesRequestDto
        {
            SortOrderChanges = [new PrivilegeSortOrderItemDto { IdPrivilege = 10, NewSortOrder = -1 }]
        });
        Assert.False(invalidSort.Success);
        Assert.Equal(400, invalidSort.StatusCode);

        // Combinar ReparentChanges + SortOrderChanges sobre el mismo privilegio 10 -> una sola llamada a priv/update
        var sync = await sut.SyncRolePrivilegesAsync("jwt-token", 1, new SyncRolePrivilegesRequestDto
        {
            ReparentChanges = [new PrivilegeReparentItemDto { IdPrivilege = 10, NewIdParent = 11 }],
            SortOrderChanges =
            [
                new PrivilegeSortOrderItemDto { IdPrivilege = 10, NewSortOrder = 0 },
                new PrivilegeSortOrderItemDto { IdPrivilege = 12, NewSortOrder = 3 }
            ]
        });

        Assert.True(sync.Success);
        Assert.Equal(1, sync.Data!.ReparentedCount);
        Assert.Equal(2, sync.Data.ReorderedCount);
        Assert.Equal(2, api.CalledEndpoints.Count(e => e == "priv/update"));
    }

    [Fact]
    public async Task MockRoleAdminService_SyncRolePrivileges_ShouldPersistSortOrderChangesAndSortTree()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        var sut = new MockRoleAdminService(mockData, sessionStore, NullLogger<MockRoleAdminService>.Instance);

        var sync = await sut.SyncRolePrivilegesAsync("mock-token", 1, new SyncRolePrivilegesRequestDto
        {
            SortOrderChanges =
            [
                new PrivilegeSortOrderItemDto { IdPrivilege = 3, NewSortOrder = 5 },
                new PrivilegeSortOrderItemDto { IdPrivilege = 300, NewSortOrder = 1 }
            ]
        }, targetSystemId: 1);

        Assert.True(sync.Success);
        Assert.Equal(2, sync.Data!.ReorderedCount);
        Assert.Equal(5, sync.Data.Items.Single(p => p.IdPrivilege == 3).SortOrder);
        Assert.Equal(1, sync.Data.Items.Single(p => p.IdPrivilege == 300).SortOrder);
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static RolesController CreateRolesController(
        IRoleAdminProviderService provider,
        ISystemAdminAuthorizationService sysAdmin,
        IPrivilegeAuthorizationService privAuth,
        string? token = "valid-token")
    {
        var controller = new RolesController(provider, sysAdmin, privAuth, NullLogger<RolesController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        if (!string.IsNullOrWhiteSpace(token))
        {
            controller.ControllerContext.HttpContext.Request.Headers.Authorization = $"Bearer {token}";
        }

        return controller;
    }

    private static MicroIdRoleAdminService CreateMicroIdRoleService(IMicroIdApiClient api)
    {
        var options = Options.Create(new MicroIdOptions
        {
            BaseUrl = "http://localhost:8021",
            SystemId = "MICROID",
            SystemNumericId = 1
        });
        return new MicroIdRoleAdminService(api, options, NullLogger<MicroIdRoleAdminService>.Instance);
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
        private readonly HashSet<(string Action, PrivilegeAction Access)> _allowed = new();
        private readonly bool _allowAll;

        private StubPrivAuth(bool allowAll) => _allowAll = allowAll;
        public StubPrivAuth(params (string Action, PrivilegeAction Access)[] grants)
        {
            foreach (var grant in grants)
            {
                _allowed.Add(grant);
            }
        }

        public static StubPrivAuth AllowAll() => new(true);

        public Task<PrivilegeAuthorizationResult> AuthorizeAsync(string token, string privilegeCodename, PrivilegeAction requiredAction, CancellationToken cancellationToken = default) =>
            AuthorizeByActionAsync(token, privilegeCodename, requiredAction, cancellationToken);

        public Task<PrivilegeAuthorizationResult> AuthorizeByActionAsync(string token, string action, PrivilegeAction requiredAccess, CancellationToken cancellationToken = default) =>
            Task.FromResult(_allowAll || _allowed.Contains((action, requiredAccess))
                ? new PrivilegeAuthorizationResult(true, 200, null)
                : new PrivilegeAuthorizationResult(false, 403, new BackendErrorDto(403, "Sin permiso.")));
    }

    private sealed class RecordingRolePrivilegesProvider : IRoleAdminProviderService
    {
        public int Calls { get; private set; }
        public int? LastTargetSystemId { get; private set; }

        public Task<RolePrivilegesTreeResult> GetRolePrivilegesTreeAsync(string token, int idRole, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            Calls++;
            LastTargetSystemId = targetSystemId;
            return Task.FromResult(new RolePrivilegesTreeResult(true, 200, new RolePrivilegesTreeResponseDto { IdRole = idRole, IdSystem = targetSystemId ?? 1 }, null));
        }

        public Task<SyncRolePrivilegesResult> SyncRolePrivilegesAsync(string token, int idRole, SyncRolePrivilegesRequestDto request, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            Calls++;
            LastTargetSystemId = targetSystemId;
            return Task.FromResult(new SyncRolePrivilegesResult(true, 200, new SyncRolePrivilegesResponseDto { IdRole = idRole, IdSystem = targetSystemId ?? 1 }, null));
        }

        public Task<RoleAdminListResult> ListRolesAsync(string token, string? status = null, string? search = null, CancellationToken cancellationToken = default, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<RoleAdminDetailResult> GetRoleAsync(string token, int idRole, CancellationToken cancellationToken = default, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<CreateRoleResult> CreateRoleAsync(string token, CreateRoleRequestDto request, CancellationToken cancellationToken = default, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<UpdateRoleResult> UpdateRoleAsync(string token, int idRole, UpdateRoleRequestDto request, CancellationToken cancellationToken = default, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<DeactivateRoleResult> DeactivateRoleAsync(string token, int idRole, DeactivateRoleRequestDto? request = null, CancellationToken cancellationToken = default, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<ReactivateRoleResult> ReactivateRoleAsync(string token, int idRole, CancellationToken cancellationToken = default, int? targetSystemId = null) => throw new NotImplementedException();
    }

    private sealed class StubMicroIdApiClient : IMicroIdApiClient
    {
        private readonly Dictionary<string, object> _responses = new(StringComparer.OrdinalIgnoreCase);
        public List<string> CalledEndpoints { get; } = new();

        public void Register<TResponse>(string endpoint, TResponse response) => _responses[endpoint] = response!;

        public Task<MicroIdApiResult<TResponse>> PostAsync<TRequest, TResponse>(
            string endpoint,
            TRequest payload,
            string? bearerToken = null,
            CancellationToken cancellationToken = default)
        {
            CalledEndpoints.Add(endpoint);
            if (_responses.TryGetValue(endpoint, out var obj) && obj is TResponse typed)
            {
                return Task.FromResult(new MicroIdApiResult<TResponse>(HttpStatusCode.OK, "SUCCESS", "OK", typed));
            }

            return Task.FromResult(new MicroIdApiResult<TResponse>(HttpStatusCode.NotFound, "ERR_NOT_FOUND", "Not mocked", default));
        }
    }
}
