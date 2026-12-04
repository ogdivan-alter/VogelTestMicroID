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
    protected IAdmUserStateService AdmUserState { get; set; } = default!;

    [Parameter]
    public BlockWork? BlockWork { get; set; }

    protected bool HasSearchFilter => !string.IsNullOrWhiteSpace(AdmUserState.SearchFilter);

    protected override void OnInitialized()
    {
        AdmUserState.OnStateChanged += HandleStateChanged;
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
