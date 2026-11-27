using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmSystem;

/// <summary>
/// Code-behind de la vista Info de Administración de Sistemas Soportados.
/// </summary>
public partial class AdmSystemInfo : ComponentBase, IDisposable
{
    [Inject]
    protected IAdmSystemStateService AdmSystemState { get; set; } = default!;

    [Parameter]
    public BlockWork? BlockWork { get; set; }

    protected override void OnInitialized()
    {
        AdmSystemState.OnStateChanged += HandleStateChanged;
    }

    private void HandleStateChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        AdmSystemState.OnStateChanged -= HandleStateChanged;
    }
}
