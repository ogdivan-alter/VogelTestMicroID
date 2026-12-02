using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmUser;

/// <summary>
/// Code-behind de la vista List de Administración de Usuarios.
/// </summary>
public partial class AdmUserList : ComponentBase, IDisposable
{
    private const string ModuleRouteAction = "/admsec/user";

    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected IAdmUserStateService AdmUserState { get; set; } = default!;

    [Inject]
    protected NavigationManager NavigationManager { get; set; } = default!;

    [Parameter]
    public BlockWork? BlockWork { get; set; }

    private string EffectiveCodename =>
        !string.IsNullOrWhiteSpace(BlockWork?.Codename) ? BlockWork.Codename : AdmUserState.ModuleCodename;

    private bool HasModuleAccess(PrivilegeAction action) =>
        SessionState.IsSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, action) ||
         SessionState.HasPrivilegeAccess(EffectiveCodename, action));

    protected bool CanRead => HasModuleAccess(PrivilegeAction.Read);

    protected bool CanCreate => HasModuleAccess(PrivilegeAction.Create);

    protected bool CanModify => HasModuleAccess(PrivilegeAction.Modify);

    protected int? ReactivatingUserId { get; private set; }

    protected bool HasSuccessMessage => !string.IsNullOrWhiteSpace(AdmUserState.SuccessMessage);

    protected bool HasErrorMessage => !string.IsNullOrWhiteSpace(AdmUserState.ErrorMessage);

    protected override void OnInitialized()
    {
        AdmUserState.OnStateChanged += HandleStateChanged;
    }

    protected bool IsActive(UserAdminItemDto item) =>
        item is not null && string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase);

    protected bool IsInactive(UserAdminItemDto item) =>
        item is not null && string.Equals(item.Status, "I", StringComparison.OrdinalIgnoreCase);

    protected bool IsReactivating(int idUser) => ReactivatingUserId == idUser;

    protected static string FormatFullName(UserAdminItemDto item)
    {
        var fullName = $"{item.FirstName} {item.LastName}".Trim();
        return string.IsNullOrWhiteSpace(fullName) ? item.Username : fullName;
    }

    protected static string FormatSysauth(string? sysauth) =>
        sysauth?.Trim().ToUpperInvariant() switch
        {
            "SELF" => "Interna",
            "LDAP" => "Directorio Activo",
            "OIDC" => "Proveedor Externo",
            _ => sysauth ?? string.Empty
        };

    protected static string FormatMfa(string? mfa) =>
        mfa?.Trim().ToUpperInvariant() switch
        {
            "NO" => "Deshabilitado",
            "TOTP" => "Aplicación autenticadora",
            "EMAIL" => "Código por correo",
            _ => mfa ?? string.Empty
        };

    protected Task HandlePageChangedAsync(int page)
    {
        AdmUserState.SetPage(page);
        return Task.CompletedTask;
    }

    protected void HandleEditClick(UserAdminItemDto item)
    {
        if (!CanModify || !CanRead || !IsActive(item))
        {
            return;
        }

        AdmUserState.ClearMessages();
        AdmUserState.SetSelectedEditId(item.IdUser);
        NavigationManager.NavigateTo("/admsec/user/edit");
    }

    protected void HandleViewClick(UserAdminItemDto item)
    {
        if (!CanRead || !IsActive(item))
        {
            return;
        }

        AdmUserState.ClearMessages();
        AdmUserState.SetSelectedEditId(item.IdUser);
        NavigationManager.NavigateTo("/admsec/user/edit");
    }

    protected async Task HandleReactivateClickAsync(UserAdminItemDto item)
    {
        if (!CanCreate || !IsInactive(item) || ReactivatingUserId.HasValue)
        {
            return;
        }

        ReactivatingUserId = item.IdUser;
        StateHasChanged();

        try
        {
            await AdmUserState.ReactivateAsync(item.IdUser);
        }
        finally
        {
            ReactivatingUserId = null;
            StateHasChanged();
        }
    }

    protected void DismissAlert() => AdmUserState.ClearMessages();

    private void HandleStateChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        AdmUserState.OnStateChanged -= HandleStateChanged;
    }
}
