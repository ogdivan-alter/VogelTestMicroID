using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmRole;

/// <summary>
/// Code-behind de la vista Filter de Administración de Roles.
/// </summary>
public partial class AdmRoleFilter : ComponentBase, IDisposable
{
    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected IAdmRoleStateService AdmRoleState { get; set; } = default!;

    [Parameter]
    public BlockWork? BlockWork { get; set; }

    protected bool CanSelectSystem =>
        SessionState.IsMicroIdSystemAdmin && AdmRoleState.AvailableSystems.Count > 0;

    protected string SelectedSystemValue
    {
        get
        {
            var effectiveId = AdmRoleState.SelectedSystemId ?? AdmRoleState.IdSystem;
            return effectiveId > 0 ? effectiveId.ToString() : string.Empty;
        }
    }

    protected bool HasSearchFilter => !string.IsNullOrWhiteSpace(AdmRoleState.SearchFilter);

    protected override void OnInitialized()
    {
        AdmRoleState.OnStateChanged += HandleStateChanged;
    }

    protected async Task HandleSystemChangedAsync(ChangeEventArgs e)
    {
        if (!CanSelectSystem)
        {
            return;
        }

        if (int.TryParse(e.Value?.ToString(), out var parsedId) && parsedId > 0)
        {
            await AdmRoleState.SetSelectedSystemAsync(parsedId);
        }
    }

    protected bool IsStatusSelected(string status) =>
        string.Equals(AdmRoleState.StatusFilter, status, StringComparison.OrdinalIgnoreCase);

    protected void HandleStatusChanged(string status) =>
        AdmRoleState.SetStatusFilter(status);

    protected bool IsAdminTypeSelected(string adminType) =>
        string.Equals(AdmRoleState.AdminTypeFilter, adminType, StringComparison.OrdinalIgnoreCase);

    protected void HandleAdminTypeChanged(string adminType) =>
        AdmRoleState.SetAdminTypeFilter(adminType);

    protected void HandleSearchInput(ChangeEventArgs e) =>
        AdmRoleState.SetSearchFilter(e.Value?.ToString() ?? string.Empty);

    protected void ClearSearchFilter() =>
        AdmRoleState.SetSearchFilter(string.Empty);

    private void HandleStateChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        AdmRoleState.OnStateChanged -= HandleStateChanged;
    }
}
