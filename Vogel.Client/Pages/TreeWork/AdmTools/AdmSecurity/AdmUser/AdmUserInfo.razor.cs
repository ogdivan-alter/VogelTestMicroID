using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmUser;

/// <summary>
/// Code-behind de la vista Info de Administración de Usuarios.
/// </summary>
public partial class AdmUserInfo : ComponentBase, IDisposable
{
    [Inject]
    protected IAdmUserStateService AdmUserState { get; set; } = default!;

    [Parameter]
    public BlockWork? BlockWork { get; set; }

    protected string DisplaySystemCode =>
        string.IsNullOrWhiteSpace(AdmUserState.SystemCode) ? "MICROID" : AdmUserState.SystemCode;

    protected override void OnInitialized()
    {
        AdmUserState.OnStateChanged += HandleStateChanged;
    }

    private void HandleStateChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        AdmUserState.OnStateChanged -= HandleStateChanged;
    }
}
