using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmSystem;

/// <summary>
/// Code-behind de la vista List de Administración de Sistemas Soportados.
/// </summary>
public partial class AdmSystemList : ComponentBase, IDisposable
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

    private bool HasModuleAccess(PrivilegeAction action) =>
        SessionState.IsMicroIdSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, action) ||
         SessionState.HasPrivilegeAccess(EffectiveCodename, action));

    protected bool CanRead => HasModuleAccess(PrivilegeAction.Read);

    protected bool CanCreate => HasModuleAccess(PrivilegeAction.Create);

    protected bool CanModify => HasModuleAccess(PrivilegeAction.Modify);

    protected int? ReactivatingSystemId { get; private set; }

    protected bool HasSuccessMessage => !string.IsNullOrWhiteSpace(AdmSystemState.SuccessMessage);

    protected bool HasErrorMessage => !string.IsNullOrWhiteSpace(AdmSystemState.ErrorMessage);

    protected override void OnInitialized()
    {
        AdmSystemState.OnStateChanged += HandleStateChanged;
    }

    protected bool IsActive(SystemAdminItemDto item) =>
        item is not null && string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase);

    protected bool IsInactive(SystemAdminItemDto item) =>
        item is not null && string.Equals(item.Status, "I", StringComparison.OrdinalIgnoreCase);

    protected bool IsReactivating(int idSystem) => ReactivatingSystemId == idSystem;

    protected static string FormatAuthOption(string? option) =>
        option?.Trim().ToUpperInvariant() switch
        {
            "SELF" => "Interna",
            "LDAP" => "Directorio Activo",
            "OIDC" => "Proveedor Externo",
            _ => option ?? string.Empty
        };

    protected Task HandlePageChangedAsync(int page)
    {
        AdmSystemState.SetPage(page);
        return Task.CompletedTask;
    }

    protected void HandleEditClick(SystemAdminItemDto item)
    {
        if (!CanModify || !CanRead || !IsActive(item))
        {
            return;
        }

        AdmSystemState.ClearMessages();
        AdmSystemState.SetSelectedEditId(item.IdSystem);
        NavigationManager.NavigateTo("/admsec/system/edit");
    }

    protected void HandleViewClick(SystemAdminItemDto item)
    {
        if (!CanRead || !IsActive(item))
        {
            return;
        }

        AdmSystemState.ClearMessages();
        AdmSystemState.SetSelectedEditId(item.IdSystem);
        NavigationManager.NavigateTo("/admsec/system/edit");
    }

    protected async Task HandleReactivateClickAsync(SystemAdminItemDto item)
    {
        if (!CanCreate || !IsInactive(item) || ReactivatingSystemId.HasValue)
        {
            return;
        }

        ReactivatingSystemId = item.IdSystem;
        StateHasChanged();

        try
        {
            await AdmSystemState.ReactivateAsync(item.IdSystem);
        }
        finally
        {
            ReactivatingSystemId = null;
            StateHasChanged();
        }
    }

    protected void DismissAlert() => AdmSystemState.ClearMessages();

    private void HandleStateChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        AdmSystemState.OnStateChanged -= HandleStateChanged;
    }
}
