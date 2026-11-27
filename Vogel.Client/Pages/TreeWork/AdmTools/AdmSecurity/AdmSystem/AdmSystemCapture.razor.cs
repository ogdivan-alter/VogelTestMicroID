using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmSystem;

/// <summary>
/// Code-behind de la vista Capture de Administración de Sistemas Soportados.
/// Renderiza el botón "Crear sistema" únicamente para administradores del sistema MICROID con permiso Create.
/// </summary>
public partial class AdmSystemCapture : ComponentBase
{
    private const string ModuleRouteAction = "/admsec/system";

    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected IAdmSystemStateService AdmSystemState { get; set; } = default!;

    [Inject]
    protected NavigationManager NavigationManager { get; set; } = default!;

    [Parameter]
    public BlockWork? BlockWork { get; set; }

    private string EffectiveCodename =>
        !string.IsNullOrWhiteSpace(BlockWork?.Codename) ? BlockWork.Codename : AdmSystemState.ModuleCodename;

    protected bool CanCreate =>
        SessionState.IsMicroIdSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, PrivilegeAction.Create) ||
         SessionState.HasPrivilegeAccess(EffectiveCodename, PrivilegeAction.Create));

    protected void HandleCreateSystemClick()
    {
        if (!CanCreate)
        {
            return;
        }

        AdmSystemState.ClearMessages();
        AdmSystemState.ClearSelectedEditId();
        NavigationManager.NavigateTo("/admsec/system/create");
    }
}
