using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmUser;

/// <summary>
/// Code-behind de la vista Filter de Administración de Usuarios.
/// </summary>
public partial class AdmUserFilter : ComponentBase, IDisposable
{
    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected IAdmUserStateService AdmUserState { get; set; } = default!;

    [Parameter]
    public BlockWork? BlockWork { get; set; }

    protected bool CanSelectSystem =>
        SessionState.IsMicroIdSystemAdmin && AdmUserState.AvailableSystems.Count > 0;

    protected string SelectedSystemValue
    {
        get
        {
            var effectiveId = AdmUserState.SelectedSystemId ?? AdmUserState.IdSystem;
            return effectiveId > 0 ? effectiveId.ToString() : string.Empty;
        }
    }

    protected bool HasSearchFilter => !string.IsNullOrWhiteSpace(AdmUserState.SearchFilter);

    protected override void OnInitialized()
    {
        AdmUserState.OnStateChanged += HandleStateChanged;
    }

    protected async Task HandleSystemChangedAsync(ChangeEventArgs e)
    {
        if (!CanSelectSystem)
        {
            return;
        }

        if (int.TryParse(e.Value?.ToString(), out var parsedId) && parsedId > 0)
        {
            await AdmUserState.SetSelectedSystemAsync(parsedId);
        }
    }

    protected bool IsStatusSelected(string status) =>
        string.Equals(AdmUserState.StatusFilter, status, StringComparison.OrdinalIgnoreCase);

    protected void HandleStatusChanged(string status) =>
        AdmUserState.SetStatusFilter(status);

    protected bool IsSysauthSelected(string sysauth) =>
        string.Equals(AdmUserState.SysauthFilter, sysauth, StringComparison.OrdinalIgnoreCase);

    protected void HandleSysauthChanged(string sysauth) =>
        AdmUserState.SetSysauthFilter(sysauth);

    protected void HandleSearchInput(ChangeEventArgs e) =>
        AdmUserState.SetSearchFilter(e.Value?.ToString() ?? string.Empty);

    protected void ClearSearchFilter() =>
        AdmUserState.SetSearchFilter(string.Empty);

    private void HandleStateChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        AdmUserState.OnStateChanged -= HandleStateChanged;
    }
}
