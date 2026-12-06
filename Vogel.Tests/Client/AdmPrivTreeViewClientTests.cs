using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmPriv;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Models;
using Xunit;

namespace Vogel.Tests.Client;

public class AdmPrivTreeViewClientTests
{
    [Fact]
    public async Task AdmPrivList_RenderTreeWithModifyPermission_ShouldShowTreeOrderButtonsEditAndNoGranularPermsOrFieldNames()
    {
        var state = CreateStubState();
        var html = await RenderAdmPrivListAsync(state, new PrivilegeAccess { Read = true, Modify = true, Create = true });

        Assert.Contains("Árbol de Privilegios", html);
        Assert.Contains("Detalle y Acciones", html);
        Assert.Contains("btnMovePrivUp", html);
        Assert.Contains("btnMovePrivDown", html);
        Assert.Contains("icons/chevron-up.svg", html);
        Assert.Contains("icons/chevron-down.svg", html);
        Assert.Contains("btnEditSelectedPriv", html);
        Assert.Contains("dropZoneRoot", html);
        Assert.DoesNotContain("Permisos Granulares", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sort_order", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("id_parent", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AdmPrivList_RenderReadOnly_ShouldHideOrderControlsAndShowViewButton()
    {
        var state = CreateStubState();
        var html = await RenderAdmPrivListAsync(state, new PrivilegeAccess { Read = true, Modify = false, Create = false });

        Assert.Contains("btnViewSelectedPriv", html);
        Assert.DoesNotContain("btnEditSelectedPriv", html);
        Assert.DoesNotContain("btnMovePrivUp", html);
        Assert.DoesNotContain("btnMovePrivDown", html);
        Assert.DoesNotContain("dropZoneRoot", html);
        Assert.DoesNotContain("data-drop-before-privilege-id=", html);
    }

    [Fact]
    public async Task AdmPrivList_RenderInactiveWithCreate_ShouldShowReactivateButton()
    {
        var state = CreateStubState(onlyInactive: true);
        var html = await RenderAdmPrivListAsync(state, new PrivilegeAccess { Read = true, Modify = true, Create = true });

        Assert.Contains("btnReactivateSelectedPriv", html);
        Assert.Contains("icons/reactivate.svg", html);
        Assert.DoesNotContain("btnEditSelectedPriv", html);
    }

    [Fact]
    public async Task AdmPrivList_MoveAndDragDrop_ShouldPersistImmediatelyAndPreventCycles()
    {
        var state = CreateStubState();
        var session = BuildAdminSession(new PrivilegeAccess { Read = true, Modify = true });
        var list = new InspectableAdmPrivList(state, session);
        list.Init();

        // Orden inicial por SortOrder ascendente: 11 (0), 12 (1), 10 (2)
        Assert.Equal([11, 12, 10], list.RootNodesPublic.Select(n => n.IdPrivilege).ToArray());

        // Bajar 11 -> guardado inmediato con SortOrderChanges
        var moved = await list.TryMovePrivilegeAsync(11, 1);
        Assert.True(moved);
        Assert.NotNull(state.LastSyncRequest);
        Assert.Contains(state.LastSyncRequest!.SortOrderChanges, s => s.IdPrivilege == 12 && s.NewSortOrder == 0);
        Assert.Contains(state.LastSyncRequest.SortOrderChanges, s => s.IdPrivilege == 11 && s.NewSortOrder == 1);

        // Ciclo: intentar mover padre 11 dentro de su hijo 13 -> bloqueado sin invocar BFF
        var previousCalls = state.SyncCalls;
        var cycle = await list.TryReparentNodeAsync(11, 13);
        Assert.False(cycle);
        Assert.Equal(previousCalls, state.SyncCalls);
        Assert.Contains("descendientes", state.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        // Drag & Drop reorder: mover 10 antes de 12 -> guardado inmediato
        var reordered = await list.TryReorderDropAsync(10, 12, insertAfter: false);
        Assert.True(reordered);
        Assert.Equal(previousCalls + 1, state.SyncCalls);
    }

    private static StubAdmPrivStateService CreateStubState(bool onlyInactive = false)
    {
        var items = onlyInactive
            ? new List<PrivilegeAdminItemDto>
            {
                new() { IdPrivilege = 50, IdSystem = 1, IdParent = 0, Codename = "old_priv", Title = "Inactivo", GroupName = "Seguridad", Action = "/old", SortOrder = 0, Status = "I" }
            }
            : new List<PrivilegeAdminItemDto>
            {
                new() { IdPrivilege = 10, IdSystem = 1, IdParent = 0, Codename = "p_c", Title = "C", GroupName = "Seguridad", Action = "/c", SortOrder = 2, Status = "A" },
                new() { IdPrivilege = 11, IdSystem = 1, IdParent = 0, Codename = "p_a", Title = "A", GroupName = "Seguridad", Action = "/a", SortOrder = 0, Status = "A" },
                new() { IdPrivilege = 12, IdSystem = 1, IdParent = 0, Codename = "p_b", Title = "B", GroupName = "Seguridad", Action = "/b", SortOrder = 1, Status = "A" },
                new() { IdPrivilege = 13, IdSystem = 1, IdParent = 11, Codename = "p_child", Title = "Hijo", GroupName = "Seguridad", Action = "/child", SortOrder = 0, Status = "A" }
            };

        return new StubAdmPrivStateService(items);
    }

    private static SessionState BuildAdminSession(PrivilegeAccess access)
    {
        var session = new SessionState();
        session.SetUser(new User
        {
            Username = "admin",
            Name = "Admin",
            IsSystemAdmin = true,
            IsMicroIdSystemAdmin = true,
            Privileges =
            [
                new Privilege
                {
                    Id = 4,
                    Codename = "admsec_priv",
                    Title = "Privilegios",
                    Action = "/admsec/priv",
                    Access = access
                }
            ]
        });
        return session;
    }

    private static async Task<string> RenderAdmPrivListAsync(StubAdmPrivStateService state, PrivilegeAccess access)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(BuildAdminSession(access));
        services.AddSingleton<IAdmPrivStateService>(state);
        services.AddSingleton<NavigationManager>(new FakeNavigationManager());

        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<AdmPrivList>();
            return WebUtility.HtmlDecode(output.ToHtmlString());
        });
    }

    private sealed class InspectableAdmPrivList : AdmPrivList
    {
        public InspectableAdmPrivList(IAdmPrivStateService state, SessionState session)
        {
            AdmPrivState = state;
            SessionState = session;
            NavigationManager = new FakeNavigationManager();
        }

        public void Init() => OnInitialized();
        public IReadOnlyList<AdmPrivTreeNodeViewModel> RootNodesPublic => RootNodes;
        protected override void RequestRender() { }
        protected override void RequestAsyncRender() { }
    }

    private sealed class FakeNavigationManager : NavigationManager
    {
        public FakeNavigationManager()
        {
            Initialize("http://localhost/", "http://localhost/admsec/priv");
        }

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    private sealed class StubAdmPrivStateService : IAdmPrivStateService
    {
        private List<PrivilegeAdminItemDto> _items;

        public StubAdmPrivStateService(List<PrivilegeAdminItemDto> items)
        {
            _items = items;
        }

        public int SyncCalls { get; private set; }
        public SyncPrivilegesHierarchyRequestDto? LastSyncRequest { get; private set; }

        public string ModuleCodename => "admsec_priv";
        public void SetModuleCodename(string? codename) { }
        public string SystemCode => "MICROID";
        public int IdSystem => 1;
        public bool IsLoading => false;
        public string? ErrorMessage { get; private set; }
        public string? SuccessMessage { get; private set; }
        public string StatusFilter => "A";
        public string TitleFilter => string.Empty;
        public string IdParentFilter => string.Empty;
        public IReadOnlyList<PrivilegeAdminItemDto> AllItems => _items;
        public IReadOnlyList<PrivilegeAdminItemDto> FilteredItems => _items;
        public int CurrentPage => 1;
        public int PageSize => 20;
        public IReadOnlyList<PrivilegeAdminItemDto> PagedItems => _items;
        public int TotalFilteredCount => _items.Count;
        public int? SelectedEditPrivilegeId { get; private set; }
        public IReadOnlyList<SystemAdminItemDto> AvailableSystems => Array.Empty<SystemAdminItemDto>();
        public int? SelectedSystemId => 1;
        public bool IsLoadingSystems => false;
        public event Action? OnStateChanged;

        public void SetSelectedEditPrivilegeId(int id) => SelectedEditPrivilegeId = id;
        public void ClearSelectedEditPrivilegeId() => SelectedEditPrivilegeId = null;
        public Task LoadAvailableSystemsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSelectedSystemAsync(int? idSystem, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<PrivilegeAdminItemDto>> GetActivePrivilegesForSystemAsync(int? targetSystemId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PrivilegeAdminItemDto>>(_items);
        public Task LoadAsync() => Task.CompletedTask;
        public Task<PrivilegeOperationResult<PrivilegeAdminItemDto>> GetByIdAsync(int id, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<PrivilegeOperationResult<CreatePrivilegeResponseDto>> CreateAsync(CreatePrivilegeRequestDto request) => throw new NotImplementedException();
        public Task<PrivilegeOperationResult<UpdatePrivilegeResponseDto>> UpdateAsync(int id, UpdatePrivilegeRequestDto request, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<PrivilegeOperationResult<DeactivatePrivilegeResponseDto>> DeactivateAsync(int id, DeactivatePrivilegeRequestDto? request = null, int? targetSystemId = null) => throw new NotImplementedException();
        public Task<PrivilegeOperationResult<ReactivatePrivilegeResponseDto>> ReactivateAsync(int id, int? targetSystemId = null) => throw new NotImplementedException();

        public Task<PrivilegeOperationResult<SyncPrivilegesHierarchyResponseDto>> SyncHierarchyAsync(
            SyncPrivilegesHierarchyRequestDto request,
            int? targetSystemId = null)
        {
            SyncCalls++;
            LastSyncRequest = request;

            foreach (var r in request.ReparentChanges)
            {
                var item = _items.FirstOrDefault(i => i.IdPrivilege == r.IdPrivilege);
                if (item is not null) item.IdParent = r.NewIdParent;
            }

            foreach (var s in request.SortOrderChanges)
            {
                var item = _items.FirstOrDefault(i => i.IdPrivilege == s.IdPrivilege);
                if (item is not null) item.SortOrder = s.NewSortOrder;
            }

            OnStateChanged?.Invoke();

            return Task.FromResult(new PrivilegeOperationResult<SyncPrivilegesHierarchyResponseDto>(
                true,
                new SyncPrivilegesHierarchyResponseDto
                {
                    IdSystem = 1,
                    Items = _items,
                    ReparentedCount = request.ReparentChanges.Count,
                    ReorderedCount = request.SortOrderChanges.Count
                },
                200,
                null));
        }

        public void ClearMessages() { ErrorMessage = null; SuccessMessage = null; }
        public void SetErrorMessage(string message) { ErrorMessage = message; OnStateChanged?.Invoke(); }
        public void ClearCatalog() { _items = new(); }
        public void SetStatusFilter(string statusFilter) { }
        public void SetTitleFilter(string titleFilter) { }
        public void SetIdParentFilter(string idParentFilter) { }
        public void SetPage(int page) { }
        public void ResetFilters() { }
    }
}
