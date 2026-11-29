using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmSystem;

/// <summary>
/// Code-behind de la vista Filter de Administración de Sistemas Soportados.
/// </summary>
public partial class AdmSystemFilter : ComponentBase, IDisposable
{
    [Inject]
    protected IAdmSystemStateService AdmSystemState { get; set; } = default!;

    [Parameter]
    public BlockWork? BlockWork { get; set; }

    protected bool HasSearchFilter => !string.IsNullOrWhiteSpace(AdmSystemState.SearchFilter);

    protected override void OnInitialized()
    {
        AdmSystemState.OnStateChanged += HandleStateChanged;
    }

    protected bool IsStatusSelected(string status) =>
        string.Equals(AdmSystemState.StatusFilter, status, StringComparison.OrdinalIgnoreCase);

    protected void HandleStatusChanged(string status) =>
        AdmSystemState.SetStatusFilter(status);

    protected bool IsSelfRegSelected(string value) =>
        string.Equals(AdmSystemState.SelfRegistrationFilter, value, StringComparison.OrdinalIgnoreCase);

    protected void HandleSelfRegChanged(string value) =>
        AdmSystemState.SetSelfRegistrationFilter(value);

    protected void HandleSearchInput(ChangeEventArgs e) =>
        AdmSystemState.SetSearchFilter(e.Value?.ToString() ?? string.Empty);

    protected void ClearSearchFilter() =>
        AdmSystemState.SetSearchFilter(string.Empty);

    private void HandleStateChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        AdmSystemState.OnStateChanged -= HandleStateChanged;
    }
}
