#pragma warning disable BL0005, CS0067
using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmRole;
using Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmUser;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Tests.Client;

/// <summary>
/// Pruebas de renderizado y lógica de componentes Blazor para "Ver Roles" (AdmUser)
/// y "Ver Privilegios" (AdmRole) cubriendo CA-01 a CA-09 (Fase 5 - T5.4).
/// </summary>
public class AdmUserRolesAndRolePrivilegesClientTests
{
    // =========================================================================
    // 1. AdmUserForm & AdmUserRolesModal ("Ver Roles")
    // =========================================================================

    [Fact]
    public async Task AdmUserForm_ViewRolesButton_ShouldBeVisibleInEditModifyAndCreateForAnySystem_AndHiddenInReadOnly()
    {
        // Edición en sistema NO-MICROID ("VOGEL") con Modify -> visible
        var editHtml = await RenderAdmUserFormAsync(
            uri: "http://localhost/admsec/user/edit",
            selectedEditId: 10,
            systemCode: "VOGEL",
            access: new PrivilegeAccess { Read = true, Modify = true });

        Assert.Contains("id=\"btnViewUserRoles\"", editHtml);
        Assert.Contains("Ver Roles", editHtml);

        // Edición en modo solo lectura (Read sin Modify) -> oculto
        var readOnlyHtml = await RenderAdmUserFormAsync(
            uri: "http://localhost/admsec/user/edit",
            selectedEditId: 10,
            systemCode: "VOGEL",
            access: new PrivilegeAccess { Read = true });

        Assert.DoesNotContain("id=\"btnViewUserRoles\"", readOnlyHtml);

        // Creación con Create -> visible
        var createHtml = await RenderAdmUserFormAsync(
            uri: "http://localhost/admsec/user/create",
            selectedEditId: null,
            systemCode: "VOGEL",
            access: new PrivilegeAccess { Read = true, Create = true });

        Assert.Contains("id=\"btnViewUserRoles\"", createHtml);
    }

    [Fact]
    public async Task AdmUserRolesModal_EditMode_ShouldRenderListsTransferAndPersistOnAccept()
    {
        var userState = new StubAdmUserStateService
        {
            RolesResult = new UserOperationResult<UserRolesResponseDto>(
                true,
                new UserRolesResponseDto
                {
                    IdUser = 5,
                    IdSystem = 1,
                    Assigned =
                    [
                        new UserRoleAssignmentItemDto { IdRole = 1, IdSystem = 1, Codename = "admin", Name = "Administrador", Status = "A" }
                    ],
                    Available =
                    [
                        new UserRoleAssignmentItemDto { IdRole = 2, IdSystem = 1, Codename = "auditor", Name = "Auditor", Status = "A" }
                    ]
                },
                200,
                null)
        };

        var modal = new InspectableAdmUserRolesModal(userState)
        {
            IdUser = 5,
            Username = "carlos.gomez",
            CanModify = true
        };

        await modal.LoadAsync();
        Assert.Equal(1, modal.AssignedCount);
        Assert.Equal(1, modal.AvailableCount);

        // Cancelar / sin cambios -> no llama al backend
        Assert.False(modal.HasPendingChangesPublic);

        // Seleccionar rol 2 (disponible) y asignar (<), seleccionar rol 1 (asignado) y desasignar (>)
        modal.SelectAvailable(2, true);
        modal.TriggerAssociate();
        modal.SelectAssigned(1, true);
        modal.TriggerDisassociate();

        Assert.True(modal.HasPendingChangesPublic);
        await modal.TriggerAcceptAsync();

        Assert.NotNull(userState.LastSyncRolesRequest);
        Assert.Equal([2], userState.LastSyncRolesRequest!.AssociateRoleIds);
        Assert.Equal([1], userState.LastSyncRolesRequest.DisassociateRoleIds);
    }

    [Fact]
    public async Task AdmUserRolesModal_CreateDraftMode_ShouldLoadAssignableRolesAndConfirmDraftWithoutCallingSync()
    {
        var userState = new StubAdmUserStateService
        {
            AssignableRolesResult = new UserOperationResult<IReadOnlyList<UserRoleAssignmentItemDto>>(
                true,
                [
                    new UserRoleAssignmentItemDto { IdRole = 10, IdSystem = 1, Codename = "op", Name = "Operador", Status = "A" },
                    new UserRoleAssignmentItemDto { IdRole = 11, IdSystem = 1, Codename = "sup", Name = "Supervisor", Status = "A" }
                ],
                200,
                null)
        };

        IReadOnlyCollection<int>? confirmedDraft = null;
        var modal = new InspectableAdmUserRolesModal(userState)
        {
            IdUser = 0,
            CanModify = true,
            OnDraftSelectionConfirmed = EventCallback.Factory.Create<IReadOnlyCollection<int>>(
                this,
                ids => confirmedDraft = ids)
        };

        await modal.LoadAsync();
        Assert.Equal(0, modal.AssignedCount);
        Assert.Equal(2, modal.AvailableCount);

        modal.SelectAvailable(11, true);
        modal.TriggerAssociate();
        await modal.TriggerAcceptAsync();

        Assert.Null(userState.LastSyncRolesRequest);
        Assert.NotNull(confirmedDraft);
        Assert.Equal([11], confirmedDraft!.ToArray());
    }

    // =========================================================================
    // 2. AdmRoleForm & AdmRolePrivilegesModal ("Ver Privilegios")
    // =========================================================================

    [Fact]
    public async Task AdmRoleForm_ViewPrivilegesButton_ShouldBeVisibleOnlyInActiveEditWithModify()
    {
        var editHtml = await RenderAdmRoleFormAsync(
            uri: "http://localhost/admsec/role/edit",
            selectedEditId: 1,
            status: "A",
            access: new PrivilegeAccess { Read = true, Modify = true });
        Assert.Contains("id=\"btnViewRolePrivileges\"", editHtml);
        Assert.Contains("Ver Privilegios", editHtml);

        var readOnlyHtml = await RenderAdmRoleFormAsync(
            uri: "http://localhost/admsec/role/edit",
            selectedEditId: 1,
            status: "A",
            access: new PrivilegeAccess { Read = true });
        Assert.DoesNotContain("id=\"btnViewRolePrivileges\"", readOnlyHtml);

        var inactiveHtml = await RenderAdmRoleFormAsync(
            uri: "http://localhost/admsec/role/edit",
            selectedEditId: 1,
            status: "I",
            access: new PrivilegeAccess { Read = true, Modify = true });
        Assert.DoesNotContain("id=\"btnViewRolePrivileges\"", inactiveHtml);

        var createHtml = await RenderAdmRoleFormAsync(
            uri: "http://localhost/admsec/role/create",
            selectedEditId: null,
            status: "A",
            access: new PrivilegeAccess { Read = true, Create = true, Modify = true });
        Assert.DoesNotContain("id=\"btnViewRolePrivileges\"", createHtml);
    }

    [Fact]
    public async Task AdmRolePrivilegesModal_TreeShouldPlaceOrphansAtRoot_ToggleWithoutCascade_DefaultReadTrue_AndEnforceReparentPrivPermission()
    {
        var roleState = CreateSampleRoleState();

        // Caso A: Administrador SIN Modify en /admsec/priv -> Drag & Drop oculto
        var htmlWithoutPrivModify = await RenderRolePrivilegesModalAsync(
            roleState,
            privAccess: new PrivilegeAccess { Read = true });
        Assert.DoesNotContain("id=\"dropZoneRoot\"", htmlWithoutPrivModify);
        Assert.DoesNotContain("id=\"rolePrivsReparentNotice\"", htmlWithoutPrivModify);
        // Huérfano 300 aparece con badge Raíz
        Assert.Contains("Huérfano", htmlWithoutPrivModify);
        Assert.Contains("Raíz", htmlWithoutPrivModify);
        // Los 7 permisos granulares están presentes en español (sin identificador en inglés)
        Assert.Contains("id=\"chkPermRead\"", htmlWithoutPrivModify);
        Assert.Contains("id=\"chkPermCreate\"", htmlWithoutPrivModify);
        Assert.Contains("id=\"chkPermModify\"", htmlWithoutPrivModify);
        Assert.Contains("id=\"chkPermDelete\"", htmlWithoutPrivModify);
        Assert.Contains("id=\"chkPermValidate\"", htmlWithoutPrivModify);
        Assert.Contains("id=\"chkPermExecute\"", htmlWithoutPrivModify);
        Assert.Contains("id=\"chkPermApprove\"", htmlWithoutPrivModify);
        Assert.Contains(">Consultar<", htmlWithoutPrivModify);
        Assert.Contains(">Aprobar<", htmlWithoutPrivModify);
        Assert.DoesNotContain("Consultar (Read)", htmlWithoutPrivModify);
        Assert.DoesNotContain("Aprobar (Approve)", htmlWithoutPrivModify);
        // El árbol muestra únicamente el título (sin codename) y el filtro indica título o código
        Assert.DoesNotContain("adm-role-tree-row__meta", htmlWithoutPrivModify);
        Assert.Contains("Filtrar privilegios por título o código...", htmlWithoutPrivModify);

        // Caso B: Administrador CON Modify en /admsec/priv -> Drag & Drop habilitado
        var htmlWithPrivModify = await RenderRolePrivilegesModalAsync(
            roleState,
            privAccess: new PrivilegeAccess { Read = true, Modify = true });
        Assert.Contains("id=\"dropZoneRoot\"", htmlWithPrivModify);
        Assert.Contains("id=\"rolePrivsReparentNotice\"", htmlWithPrivModify);
        Assert.Contains("draggable=\"true\"", htmlWithPrivModify);
    }

    [Fact]
    public async Task AdmRolePrivilegesModal_MutationsAndCyclePrevention_ShouldComputeAccurateDeltaAndPersistOnAccept()
    {
        var roleState = CreateSampleRoleState();
        var session = BuildAdminSession(privAccess: new PrivilegeAccess { Read = true, Modify = true });

        var modal = new InspectableAdmRolePrivilegesModal(roleState, session)
        {
            IdRole = 1,
            TargetSystemId = 1,
            RoleName = "Admin",
            RoleCodename = "admin",
            CanModify = true
        };

        await modal.LoadAsync();

        // Huérfano 300 (parent 999 inactivo) debe quedar en RootNodes con IsOrphaned = true
        var orphanRoot = modal.RootNodesPublic.Single(n => n.IdPrivilege == 300);
        Assert.True(orphanRoot.IsOrphaned);

        // El filtro busca solo por título o código (NO por GroupName)
        modal.TriggerSearchFilter("Reportes");
        Assert.Empty(modal.RootNodesPublic);
        modal.TriggerSearchFilter("orphan_priv");
        Assert.Single(modal.RootNodesPublic);
        modal.TriggerSearchFilter(string.Empty);

        // 1) Marcar padre 100 NO debe marcar al hijo 101 (sin cascada); hijo 101 ya estaba desmarcado,
        //    marcar 101 debe asignar Read = true y demás 6 en false.
        modal.TriggerToggleAssign(101, true);
        var node101 = modal.GetNode(101);
        Assert.True(node101.IsAssigned);
        Assert.True(node101.Access.Read);
        Assert.False(node101.Access.Create);
        Assert.False(node101.Access.Approve);

        // Desmarcar 100 (estaba asignado)
        modal.TriggerToggleAssign(100, false);
        Assert.True(modal.GetNode(101).IsAssigned); // independiente!

        // 2) Editar permiso granular de 101 (activar Approve)
        modal.TriggerSelectNode(101);
        modal.TriggerUpdatePermission(a => a with { Approve = true });

        // 3) Prevención de ciclos: intentar mover 100 dentro de su hijo 101 -> bloqueado!
        Assert.False(modal.TryReparentNode(100, 101));
        Assert.False(string.IsNullOrWhiteSpace(modal.ErrorMessagePublic));

        // 4) Mover 300 dentro de 100 (válido) y aceptar cambios
        Assert.True(modal.TryReparentNode(300, 100));
        await modal.TriggerAcceptAsync();

        Assert.NotNull(roleState.LastSyncRequest);
        var req = roleState.LastSyncRequest!;
        Assert.Contains(req.AddPrivileges, a => a.IdPrivilege == 101 && a.Access.Read && a.Access.Approve);
        Assert.Contains(100, req.RemovePrivilegeIds);
        Assert.Contains(req.ReparentChanges, r => r.IdPrivilege == 300 && r.NewIdParent == 100);
    }

    [Fact]
    public async Task AdmRolePrivilegesModal_SortOrderButtonsAndDragDropReorder_ShouldOrderTreeAndPersistSortOrderChanges()
    {
        var roleState = new StubAdmRoleStateService
        {
            TreeResult = new RoleOperationResult<RolePrivilegesTreeResponseDto>(
                true,
                new RolePrivilegesTreeResponseDto
                {
                    IdRole = 1,
                    IdSystem = 1,
                    Items =
                    [
                        new RolePrivilegeNodeDto { IdPrivilege = 10, IdSystem = 1, IdParent = 0, Codename = "p_c", GroupName = "G", Title = "C", Action = "/c", SortOrder = 2, Status = "A", IsAssigned = true, Access = PrivilegeAccessDto.DefaultAssociated() },
                        new RolePrivilegeNodeDto { IdPrivilege = 11, IdSystem = 1, IdParent = 0, Codename = "p_a", GroupName = "G", Title = "A", Action = "/a", SortOrder = 0, Status = "A", IsAssigned = true, Access = PrivilegeAccessDto.DefaultAssociated() },
                        new RolePrivilegeNodeDto { IdPrivilege = 12, IdSystem = 1, IdParent = 0, Codename = "p_b", GroupName = "G", Title = "B", Action = "/b", SortOrder = 1, Status = "A", IsAssigned = true, Access = PrivilegeAccessDto.DefaultAssociated() },
                        new RolePrivilegeNodeDto { IdPrivilege = 13, IdSystem = 1, IdParent = 11, Codename = "p_child", GroupName = "G", Title = "Hijo", Action = "/child", SortOrder = 0, Status = "A", IsAssigned = false, Access = PrivilegeAccessDto.None() }
                    ]
                },
                200,
                null)
        };

        var session = BuildAdminSession(privAccess: new PrivilegeAccess { Read = true, Modify = true });
        var modal = new InspectableAdmRolePrivilegesModal(roleState, session)
        {
            IdRole = 1,
            TargetSystemId = 1,
            CanModify = true
        };

        await modal.LoadAsync();

        // Orden inicial por sort_order ascendente: 11 (0), 12 (1), 10 (2)
        Assert.Equal([11, 12, 10], modal.RootNodesPublic.Select(n => n.IdPrivilege).ToArray());

        // Subir el primero no hace nada; subir 12 lo pone primero -> [12, 11, 10]
        Assert.False(modal.TryMovePrivilegeUp(11));
        Assert.True(modal.TryMovePrivilegeUp(12));
        Assert.Equal([12, 11, 10], modal.RootNodesPublic.Select(n => n.IdPrivilege).ToArray());

        // Bajar el último no hace nada; bajar 11 lo pone último -> [12, 10, 11]
        Assert.False(modal.TryMovePrivilegeDown(10));
        Assert.True(modal.TryMovePrivilegeDown(11));
        Assert.Equal([12, 10, 11], modal.RootNodesPublic.Select(n => n.IdPrivilege).ToArray());

        // Drag & drop reorder: mover 10 antes de 12 -> [10, 12, 11]
        Assert.True(modal.TryReorderDrop(10, 12, insertAfter: false));
        Assert.Equal([10, 12, 11], modal.RootNodesPublic.Select(n => n.IdPrivilege).ToArray());

        // Prevención de ciclo en drag & drop reorder: no se puede mover padre 11 al nivel de su hijo 13
        Assert.False(modal.TryReorderDrop(11, 13, insertAfter: false));
        Assert.Contains("padre de sí mismo", modal.ErrorMessagePublic ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        await modal.TriggerAcceptAsync();
        Assert.NotNull(roleState.LastSyncRequest);
        var req = roleState.LastSyncRequest!;
        Assert.Contains(req.SortOrderChanges, s => s.IdPrivilege == 10 && s.NewSortOrder == 0);
        Assert.Contains(req.SortOrderChanges, s => s.IdPrivilege == 11 && s.NewSortOrder == 2);
        Assert.DoesNotContain(req.SortOrderChanges, s => s.IdPrivilege == 12);
    }

    [Fact]
    public async Task AdmRolePrivilegesModal_RenderOrderButtons_ShouldRespectCanReparentInDom()
    {
        var roleState = CreateSampleRoleState();

        var htmlAllowed = await RenderRolePrivilegesModalAsync(roleState, new PrivilegeAccess { Read = true, Modify = true });
        Assert.Contains("btnMoveSelectedPrivilegeUp", htmlAllowed);
        Assert.Contains("btnMoveSelectedPrivilegeDown", htmlAllowed);
        Assert.DoesNotContain("btnMoveUpPriv_", htmlAllowed);
        Assert.DoesNotContain("btnMoveDownPriv_", htmlAllowed);
        Assert.DoesNotContain("sort_order", htmlAllowed, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("icons/chevron-up.svg", htmlAllowed);
        Assert.Contains("icons/chevron-down.svg", htmlAllowed);
        Assert.Contains("data-drop-before-privilege-id=\"100\"", htmlAllowed);

        var htmlDenied = await RenderRolePrivilegesModalAsync(roleState, new PrivilegeAccess { Read = true, Modify = false });
        Assert.DoesNotContain("btnMoveSelectedPrivilegeUp", htmlDenied);
        Assert.DoesNotContain("btnMoveSelectedPrivilegeDown", htmlDenied);
        Assert.DoesNotContain("data-drop-before-privilege-id=", htmlDenied);
    }

    [Fact]
    public void RolePrivilegeTreeNodeCss_ShouldIsolateNodeRulesAndModalCssShouldNotContainOrphanNodeRules()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var nodeCssPath = Path.Combine(repoRoot, "Vogel.Client", "Pages", "TreeWork", "AdmTools", "AdmSecurity", "AdmRole", "RolePrivilegeTreeNode.razor.css");
        var modalCssPath = Path.Combine(repoRoot, "Vogel.Client", "Pages", "TreeWork", "AdmTools", "AdmSecurity", "AdmRole", "AdmRolePrivilegesModal.razor.css");

        var nodeCss = File.ReadAllText(nodeCssPath);
        var modalCss = File.ReadAllText(modalCssPath);

        Assert.Contains(".adm-role-tree-children", nodeCss, StringComparison.Ordinal);
        Assert.Contains(".adm-role-tree-row", nodeCss, StringComparison.Ordinal);
        Assert.Contains(".adm-role-tree-row--selected", nodeCss, StringComparison.Ordinal);
        Assert.Contains(".adm-role-tree-row__select", nodeCss, StringComparison.Ordinal);
        Assert.Contains(".adm-role-tree-row__badge", nodeCss, StringComparison.Ordinal);
        Assert.Contains(".adm-role-tree-row__checkbox", nodeCss, StringComparison.Ordinal);

        Assert.Contains(".adm-role-tree-root", modalCss, StringComparison.Ordinal);
        Assert.DoesNotContain(".adm-role-tree-children", modalCss, StringComparison.Ordinal);
        Assert.DoesNotContain(".adm-role-tree-row", modalCss, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AdmRolePrivilegesModal_TryReparentNode_WhenTargetParentUnchanged_ShouldReturnFalseNoOp()
    {
        var roleState = CreateSampleRoleState();
        var session = BuildAdminSession(privAccess: new PrivilegeAccess { Read = true, Modify = true });
        var modal = new InspectableAdmRolePrivilegesModal(roleState, session)
        {
            IdRole = 1,
            TargetSystemId = 1,
            CanModify = true
        };

        await modal.LoadAsync();

        // 101 ya tiene IdParent == 100 -> debe ser no-op (false)
        Assert.False(modal.TryReparentNode(101, 100));
        // 100 ya tiene IdParent == 0 -> debe ser no-op (false)
        Assert.False(modal.TryReparentNode(100, 0));
        Assert.Null(modal.ErrorMessagePublic);
    }

    // =========================================================================
    // Helpers & Stubs
    // =========================================================================

    private static StubAdmRoleStateService CreateSampleRoleState()
    {
        return new StubAdmRoleStateService
        {
            TreeResult = new RoleOperationResult<RolePrivilegesTreeResponseDto>(
                true,
                new RolePrivilegesTreeResponseDto
                {
                    IdRole = 1,
                    IdSystem = 1,
                    Items =
                    [
                        new RolePrivilegeNodeDto
                        {
                            IdPrivilege = 100,
                            IdSystem = 1,
                            IdParent = 0,
                            Codename = "admsec",
                            GroupName = "Seguridad",
                            Title = "Seguridad",
                            Action = "/admsec",
                            Status = "A",
                            IsAssigned = true,
                            Access = new PrivilegeAccessDto { Read = true, Modify = true }
                        },
                        new RolePrivilegeNodeDto
                        {
                            IdPrivilege = 101,
                            IdSystem = 1,
                            IdParent = 100,
                            Codename = "adm_user",
                            GroupName = "Seguridad",
                            Title = "Usuarios",
                            Action = "/admsec/user",
                            Status = "A",
                            IsAssigned = false,
                            Access = PrivilegeAccessDto.None()
                        },
                        new RolePrivilegeNodeDto
                        {
                            IdPrivilege = 300,
                            IdSystem = 1,
                            IdParent = 999, // Padre inactivo/inexistente -> huérfano
                            Codename = "orphan_priv",
                            GroupName = "Reportes",
                            Title = "Huérfano",
                            Action = "/reports/orphan",
                            Status = "A",
                            IsAssigned = false,
                            Access = PrivilegeAccessDto.None()
                        }
                    ]
                },
                200,
                null)
        };
    }

    private static SessionState BuildAdminSession(
        PrivilegeAccess? userAccess = null,
        PrivilegeAccess? roleAccess = null,
        PrivilegeAccess? privAccess = null)
    {
        var session = new SessionState();
        var privileges = new List<Privilege>();

        if (userAccess is not null)
        {
            privileges.Add(new Privilege { Id = 1, Codename = "adm_user", Action = "/admsec/user", Access = userAccess });
        }

        if (roleAccess is not null)
        {
            privileges.Add(new Privilege { Id = 2, Codename = "adm_role", Action = "/admsec/role", Access = roleAccess });
        }

        if (privAccess is not null)
        {
            privileges.Add(new Privilege { Id = 3, Codename = "adm_priv", Action = "/admsec/priv", Access = privAccess });
        }

        session.SetUser(new User
        {
            Username = "admin",
            Locked = UserLockStatus.None,
            IsSystemAdmin = true,
            IsMicroIdSystemAdmin = false,
            Privileges = privileges
        });
        return session;
    }

    private static async Task<string> RenderAdmUserFormAsync(
        string uri,
        int? selectedEditId,
        string systemCode,
        PrivilegeAccess access)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var nav = new TestNavigationManager(uri);
        services.AddSingleton<NavigationManager>(nav);
        services.AddSingleton(BuildAdminSession(userAccess: access));
        services.AddSingleton<ISecureSessionStorageService>(new StubSecureStorage());
        services.AddSingleton<IAdmUserStateService>(new StubAdmUserStateService
        {
            SystemCode = systemCode,
            SelectedEditId = selectedEditId,
            ByIdResult = new UserOperationResult<UserAdminItemDto>(
                true,
                new UserAdminItemDto
                {
                    IdUser = selectedEditId ?? 1,
                    Username = "carlos.gomez",
                    Sysauth = "self",
                    Mfa = "NO",
                    FirstName = "Carlos",
                    LastName = "Gómez",
                    Email = "carlos@vogel.local",
                    Status = "A"
                },
                200,
                null)
        });

        return await RenderAsync<AdmUserForm>(services);
    }

    private static async Task<string> RenderAdmRoleFormAsync(
        string uri,
        int? selectedEditId,
        string status,
        PrivilegeAccess access)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var nav = new TestNavigationManager(uri);
        services.AddSingleton<NavigationManager>(nav);
        services.AddSingleton(BuildAdminSession(roleAccess: access));
        services.AddSingleton<ISecureSessionStorageService>(new StubSecureStorage());
        services.AddSingleton<IAdmRoleStateService>(new StubAdmRoleStateService
        {
            SelectedEditId = selectedEditId,
            ByIdResult = new RoleOperationResult<RoleAdminItemDto>(
                true,
                new RoleAdminItemDto
                {
                    IdRole = selectedEditId ?? 1,
                    IdSystem = 1,
                    Codename = "auditor",
                    Name = "Auditor",
                    Status = status
                },
                200,
                null)
        });

        return await RenderAsync<AdmRoleForm>(services);
    }

    private static async Task<string> RenderRolePrivilegesModalAsync(
        StubAdmRoleStateService roleState,
        PrivilegeAccess privAccess)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(BuildAdminSession(privAccess: privAccess));
        services.AddSingleton<IAdmRoleStateService>(roleState);

        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(AdmRolePrivilegesModal.IdRole)] = 1,
            [nameof(AdmRolePrivilegesModal.TargetSystemId)] = 1,
            [nameof(AdmRolePrivilegesModal.RoleName)] = "Admin",
            [nameof(AdmRolePrivilegesModal.RoleCodename)] = "admin",
            [nameof(AdmRolePrivilegesModal.CanModify)] = true
        });

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<AdmRolePrivilegesModal>(parameters);
            return WebUtility.HtmlDecode(output.ToHtmlString());
        });
    }

    private static async Task<string> RenderAsync<TComponent>(IServiceCollection services)
        where TComponent : IComponent
    {
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<TComponent>();
            return WebUtility.HtmlDecode(output.ToHtmlString());
        });
    }

    private sealed class InspectableAdmUserRolesModal : AdmUserRolesModal
    {
        public InspectableAdmUserRolesModal(IAdmUserStateService state) => AdmUserState = state;
        public Task LoadAsync() => OnParametersSetAsync();
        public int AssignedCount => AssignedRolesCount;
        public int AvailableCount => AvailableRolesCount;
        public bool HasPendingChangesPublic => HasPendingChanges;
        public void SelectAvailable(int idRole, bool selected) => ToggleAvailableSelection(idRole, new ChangeEventArgs { Value = selected });
        public void SelectAssigned(int idRole, bool selected) => ToggleAssignedSelection(idRole, new ChangeEventArgs { Value = selected });
        public void TriggerAssociate() => HandleAssociateSelected();
        public void TriggerDisassociate() => HandleDisassociateSelected();
        public Task TriggerAcceptAsync() => HandleAcceptChangesAsync();
    }

    private sealed class InspectableAdmRolePrivilegesModal : AdmRolePrivilegesModal
    {
        public InspectableAdmRolePrivilegesModal(IAdmRoleStateService state, SessionState session)
        {
            AdmRoleState = state;
            SessionState = session;
        }

        public Task LoadAsync() => OnParametersSetAsync();
        public IReadOnlyList<RolePrivilegeNodeViewModel> RootNodesPublic => RootNodes;
        public string? ErrorMessagePublic => ErrorMessage;
        public RolePrivilegeNodeViewModel GetNode(int id) => RootNodes
            .SelectMany(Flatten)
            .First(n => n.IdPrivilege == id);
        public void TriggerToggleAssign(int id, bool assigned) => HandleToggleAssign((id, assigned));
        public void TriggerSelectNode(int id) => HandleSelectNode(id);
        public void TriggerSearchFilter(string term) => HandleSearchFilterInput(new ChangeEventArgs { Value = term });
        public void TriggerUpdatePermission(Func<PrivilegeAccessDto, PrivilegeAccessDto> fn) => UpdatePermission(fn);
        public Task TriggerAcceptAsync() => HandleAcceptChangesAsync();

        private static IEnumerable<RolePrivilegeNodeViewModel> Flatten(RolePrivilegeNodeViewModel node)
        {
            yield return node;
            foreach (var child in node.Children.SelectMany(Flatten))
            {
                yield return child;
            }
        }
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager(string uri) => Initialize("http://localhost/", uri);
        protected override void NavigateToCore(string uri, NavigationOptions options) => Uri = ToAbsoluteUri(uri).ToString();
    }

    private sealed class StubSecureStorage : ISecureSessionStorageService
    {
        public ValueTask SetItemEncryptedAsync(string key, string plainValue) => ValueTask.CompletedTask;
        public ValueTask SetItemEncryptedObjectAsync<T>(string key, T value) => ValueTask.CompletedTask;
        public ValueTask<string?> GetItemDecryptedAsync(string key) => ValueTask.FromResult<string?>("token");
        public ValueTask<T?> GetItemDecryptedObjectAsync<T>(string key) => ValueTask.FromResult<T?>(default);
        public ValueTask RemoveItemAsync(string key) => ValueTask.CompletedTask;
        public ValueTask ClearAsync() => ValueTask.CompletedTask;
        public ValueTask SetActiveIdParentAsync(int idParent) => ValueTask.CompletedTask;
        public ValueTask<int> GetActiveIdParentAsync() => ValueTask.FromResult(0);
    }

    private sealed class StubAdmUserStateService : IAdmUserStateService
    {
        public string ModuleCodename => "adm_user";
        public void SetModuleCodename(string? codename) { }
        public string SystemCode { get; set; } = "MICROID";
        public int IdSystem => 1;
        public bool IsLoading => false;
        public string? ErrorMessage => null;
        public string? SuccessMessage => null;
        public string StatusFilter => "A";
        public string SysauthFilter => "ALL";
        public string SearchFilter => string.Empty;
        public IReadOnlyList<UserAdminItemDto> AllItems => [];
        public IReadOnlyList<UserAdminItemDto> FilteredItems => [];
        public IReadOnlyList<UserAdminItemDto> PagedItems => [];
        public int CurrentPage => 1;
        public int PageSize => 10;
        public int TotalFilteredCount => 0;
        public int TotalCount => 0;
        public int ActiveCount => 0;
        public int InactiveCount => 0;
        public int? SelectedEditId { get; set; }
        public event Action? OnStateChanged;

        public UserOperationResult<UserAdminItemDto> ByIdResult { get; set; } = new(false, null, 404, "No encontrado");
        public UserOperationResult<IReadOnlyList<UserRoleAssignmentItemDto>> AssignableRolesResult { get; set; } =
            new(true, [], 200, null);
        public UserOperationResult<UserRolesResponseDto> RolesResult { get; set; } =
            new(true, new UserRolesResponseDto(), 200, null);
        public SyncUserRolesRequestDto? LastSyncRolesRequest { get; private set; }

        public Task LoadAsync() => Task.CompletedTask;
        public void SetSelectedEditId(int id) => SelectedEditId = id;
        public void ClearSelectedEditId() => SelectedEditId = null;
        public Task<UserOperationResult<UserAdminItemDto>> GetByIdAsync(int id) => Task.FromResult(ByIdResult);
        public Task<UserOperationResult<CreateUserResponseDto>> CreateAsync(CreateUserRequestDto request) => throw new NotImplementedException();
        public Task<UserOperationResult<UpdateUserResponseDto>> UpdateAsync(int id, UpdateUserRequestDto request) => throw new NotImplementedException();
        public Task<UserOperationResult<DeactivateUserResponseDto>> DeactivateAsync(int id, DeactivateUserRequestDto? request = null) => throw new NotImplementedException();
        public Task<UserOperationResult<ReactivateUserResponseDto>> ReactivateAsync(int id) => throw new NotImplementedException();
        public Task<UserOperationResult<UserSearchResponseDto>> SearchGlobalUsersAsync(string term, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserOperationResult<EnrollExistingUserResponseDto>> EnrollExistingUserAsync(int idUser, EnrollExistingUserRequestDto request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserOperationResult<UserSystemsResponseDto>> GetUserSystemsAsync(int idUser, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserOperationResult<IReadOnlyList<UserSystemAssignmentItemDto>>> GetActiveSystemsForNewUserAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserOperationResult<SyncUserSystemsResponseDto>> SyncUserSystemsAsync(int idUser, SyncUserSystemsRequestDto request, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public Task<UserOperationResult<IReadOnlyList<UserRoleAssignmentItemDto>>> GetAssignableRolesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(AssignableRolesResult);

        public Task<UserOperationResult<UserRolesResponseDto>> GetUserRolesAsync(int idUser, CancellationToken cancellationToken = default) =>
            Task.FromResult(RolesResult);

        public Task<UserOperationResult<SyncUserRolesResponseDto>> SyncUserRolesAsync(int idUser, SyncUserRolesRequestDto request, CancellationToken cancellationToken = default)
        {
            LastSyncRolesRequest = request;
            return Task.FromResult(new UserOperationResult<SyncUserRolesResponseDto>(
                true,
                new SyncUserRolesResponseDto
                {
                    IdUser = idUser,
                    IdSystem = 1,
                    AddedCount = request.AssociateRoleIds.Count,
                    RemovedCount = request.DisassociateRoleIds.Count
                },
                200,
                null));
        }

        public void ClearMessages() { }
        public void SetErrorMessage(string message) { }
        public void ClearCatalog() { }
        public void SetStatusFilter(string statusFilter) { }
        public void SetSysauthFilter(string sysauthFilter) { }
        public void SetSearchFilter(string searchFilter) { }
        public void SetPage(int page) { }
        public void ResetFilters() { }
    }

    private sealed class StubAdmRoleStateService : IAdmRoleStateService
    {
        public string ModuleCodename => "adm_role";
        public void SetModuleCodename(string? codename) { }
        public string SystemCode => "VOGEL";
        public int IdSystem => 1;
        public bool IsLoading => false;
        public string? ErrorMessage => null;
        public string? SuccessMessage => null;
        public string StatusFilter => "A";
        public string AdminTypeFilter => "ALL";
        public string SearchFilter => string.Empty;
        public IReadOnlyList<RoleAdminItemDto> AllItems => [];
        public IReadOnlyList<RoleAdminItemDto> FilteredItems => [];
        public IReadOnlyList<RoleAdminItemDto> PagedItems => [];
        public int CurrentPage => 1;
        public int PageSize => 10;
        public int TotalFilteredCount => 0;
        public int TotalCount => 0;
        public int ActiveCount => 0;
        public int InactiveCount => 0;
        public int? SelectedEditId { get; set; }
        public IReadOnlyList<SystemAdminItemDto> AvailableSystems => [];
        public int? SelectedSystemId => 1;
        public bool IsLoadingSystems => false;
        public event Action? OnStateChanged;

        public RoleOperationResult<RoleAdminItemDto> ByIdResult { get; set; } = new(false, null, 404, "No encontrado");
        public RoleOperationResult<RolePrivilegesTreeResponseDto> TreeResult { get; set; } =
            new(true, new RolePrivilegesTreeResponseDto(), 200, null);
        public SyncRolePrivilegesRequestDto? LastSyncRequest { get; private set; }

        public Task LoadAsync() => Task.CompletedTask;
        public Task LoadAvailableSystemsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSelectedSystemAsync(int? idSystem, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void SetSelectedEditId(int id) => SelectedEditId = id;
        public void ClearSelectedEditId() => SelectedEditId = null;
        public Task<RoleOperationResult<RoleAdminItemDto>> GetByIdAsync(int id, int? targetSystemId = null) => Task.FromResult(ByIdResult);
        public Task<RoleOperationResult<CreateRoleResponseDto>> CreateAsync(CreateRoleRequestDto request) => throw new NotImplementedException();
        public Task<RoleOperationResult<UpdateRoleResponseDto>> UpdateAsync(int id, UpdateRoleRequestDto request, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<RoleOperationResult<DeactivateRoleResponseDto>> DeactivateAsync(int id, DeactivateRoleRequestDto? request = null, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<RoleOperationResult<ReactivateRoleResponseDto>> ReactivateAsync(int id, int? targetSystemId = null) => throw new NotImplementedException();

        public Task<RoleOperationResult<RolePrivilegesTreeResponseDto>> GetRolePrivilegesAsync(int idRole, int? targetSystemId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(TreeResult);

        public Task<RoleOperationResult<SyncRolePrivilegesResponseDto>> SyncRolePrivilegesAsync(int idRole, SyncRolePrivilegesRequestDto request, int? targetSystemId = null, CancellationToken cancellationToken = default)
        {
            LastSyncRequest = request;
            return Task.FromResult(new RoleOperationResult<SyncRolePrivilegesResponseDto>(
                true,
                new SyncRolePrivilegesResponseDto
                {
                    IdRole = idRole,
                    IdSystem = targetSystemId ?? 1,
                    Items = TreeResult.Data?.Items ?? [],
                    AddedCount = request.AddPrivileges.Count,
                    UpdatedCount = request.UpdatePrivileges.Count,
                    RemovedCount = request.RemovePrivilegeIds.Count,
                    ReparentedCount = request.ReparentChanges.Count
                },
                200,
                null));
        }

        public void ClearMessages() { }
        public void SetErrorMessage(string message) { }
        public void ClearCatalog() { }
        public void SetStatusFilter(string statusFilter) { }
        public void SetAdminTypeFilter(string adminTypeFilter) { }
        public void SetSearchFilter(string searchFilter) { }
        public void SetPage(int page) { }
        public void ResetFilters() { }
    }
}
