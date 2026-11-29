using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmRole;

/// <summary>
/// Code-behind de la vista Info de Administración de Roles.
/// </summary>
public partial class AdmRoleInfo : ComponentBase, IDisposable
{
    [Inject]
    protected IAdmRoleStateService AdmRoleState { get; set; } = default!;

    [Parameter]
    public BlockWork? BlockWork { get; set; }

    protected string DisplaySystemCode =>
        string.IsNullOrWhiteSpace(AdmRoleState.SystemCode) ? "MICROID" : AdmRoleState.SystemCode;

    protected override void OnInitialized()
    {
        AdmRoleState.OnStateChanged += HandleStateChanged;
    }

    private void HandleStateChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        AdmRoleState.OnStateChanged -= HandleStateChanged;
    }
}
