using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmSystem;

/// <summary>
/// Code-behind del formulario de Administración de Sistemas Soportados
/// para creación (/admsec/system/create) y detalle/edición/inactivación (/admsec/system/edit).
/// Impone guard doble obligatorio (IsMicroIdSystemAdmin + permiso RBAC).
/// </summary>
public partial class AdmSystemForm : ComponentBase, IDisposable
{
    protected const int MaxAliasLength = 50;
    protected const int MaxNameLength = 150;
    protected const int MaxDelDescriptionLength = 500;

    private const string ModuleRouteAction = "/admsec/system";
    private static readonly Regex AliasRegex = new(@"^[a-zA-Z0-9_-]+$", RegexOptions.Compiled);

    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected NavigationManager NavigationManager { get; set; } = default!;

    [Inject]
    protected IAdmSystemStateService AdmSystemState { get; set; } = default!;

    [Inject]
    protected ISecureSessionStorageService SecureStorage { get; set; } = default!;

    protected bool IsEditMode { get; private set; }
    protected bool IsLoadingInitial { get; private set; }
    protected bool IsSaving { get; private set; }
    protected bool IsDeactivating { get; private set; }
    protected bool IsDeactivated { get; private set; }
    protected bool LoadFailed { get; private set; }
    protected bool ShowDeactivateConfirm { get; private set; }
    protected bool ShowExitConfirm { get; private set; }

    protected string? SuccessMessage { get; private set; }
    protected string? ErrorMessage { get; private set; }

    protected int IdSystem { get; private set; }
    protected string Status { get; private set; } = "A";
    protected string Alias { get; set; } = string.Empty;
    protected string Name { get; set; } = string.Empty;
    protected bool AuthSelf { get; set; } = true;
    protected bool AuthLdap { get; set; }
    protected bool AuthOidc { get; set; }
    protected bool AllowSelfRegistration { get; set; }
    protected string DelDescription { get; set; } = string.Empty;

    private readonly Dictionary<string, string> _fieldErrors = new(StringComparer.Ordinal);
    private string? _lastInitializedRouteKey;

    private bool HasModuleAccess(PrivilegeAction action) =>
        SessionState.IsMicroIdSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, action) ||
         SessionState.HasPrivilegeAccess(AdmSystemState.ModuleCodename, action));

    protected bool CanRead => HasModuleAccess(PrivilegeAction.Read);
    protected bool CanCreate => HasModuleAccess(PrivilegeAction.Create);
    protected bool CanModify => HasModuleAccess(PrivilegeAction.Modify);
    protected bool CanDelete => HasModuleAccess(PrivilegeAction.Delete);

    protected bool IsReadOnlyView => IsEditMode && !CanModify;

    protected string HeaderTitle =>
        !IsEditMode
            ? "Crear Sistema Soportado"
            : (IsReadOnlyView ? "Detalle de Sistema Soportado" : "Editar Sistema Soportado");

    protected string PageTitleText => $"{HeaderTitle} — Vogel";

    protected string SubmitButtonText => IsEditMode ? "Guardar Cambios" : "Crear Sistema";

    protected bool RequiresExitConfirmation =>
        !IsReadOnlyView && !IsDeactivated && !LoadFailed && !IsLoadingInitial && CanSubmitForm;

    protected bool IsFormDisabled => IsSaving || IsDeactivating || IsDeactivated || LoadFailed || IsReadOnlyView;

    protected bool CanSubmitForm => !LoadFailed && !IsDeactivated && (IsEditMode ? CanModify : CanCreate);

    protected bool CanShowDeactivateSection => IsEditMode && CanDelete && !IsDeactivated && !LoadFailed;

    protected bool IsRouteAuthorized =>
        SessionState.IsAuthenticated &&
        SessionState.IsMicroIdSystemAdmin &&
        (string.Equals(GetNormalizedRelativePath(), "admsec/system/edit", StringComparison.OrdinalIgnoreCase)
            ? CanRead
            : CanCreate);

    protected string StatusDisplayText =>
        string.Equals(Status, "A", StringComparison.OrdinalIgnoreCase) ? "Activo" : "Inactivo";

    protected override async Task OnParametersSetAsync()
    {
        if (!SessionState.IsAuthenticated)
        {
            AdmSystemState.ClearSelectedEditId();
            NavigationManager.NavigateTo("/login", replace: true);
            return;
        }

        if (!SessionState.IsMicroIdSystemAdmin)
        {
            AdmSystemState.ClearSelectedEditId();
            NavigationManager.NavigateTo("/", replace: true);
            return;
        }

        var relativePath = GetNormalizedRelativePath();
        var editRoute = string.Equals(relativePath, "admsec/system/edit", StringComparison.OrdinalIgnoreCase);

        if (!editRoute && !CanCreate)
        {
            AdmSystemState.ClearSelectedEditId();
            AdmSystemState.SetErrorMessage("No cuenta con permisos para crear sistemas soportados.");
            NavigationManager.NavigateTo("/admsec/system", replace: true);
            return;
        }

        if (editRoute && !CanRead)
        {
            AdmSystemState.ClearSelectedEditId();
            AdmSystemState.SetErrorMessage("No cuenta con permisos para consultar o editar sistemas soportados.");
            NavigationManager.NavigateTo("/admsec/system", replace: true);
            return;
        }

        var selectedId = editRoute ? AdmSystemState.SelectedEditId : null;
        var routeKey = editRoute ? $"edit:{selectedId?.ToString() ?? "none"}" : "create";

        if (string.Equals(_lastInitializedRouteKey, routeKey, StringComparison.Ordinal))
        {
            return;
        }

        _lastInitializedRouteKey = routeKey;
        IsEditMode = editRoute;
        SuccessMessage = null;
        ErrorMessage = null;
        _fieldErrors.Clear();
        ShowDeactivateConfirm = false;
        ShowExitConfirm = false;
        DelDescription = string.Empty;
        LoadFailed = false;
        IsDeactivated = false;

        if (IsEditMode)
        {
            if (!selectedId.HasValue || selectedId.Value <= 0)
            {
                AdmSystemState.ClearSelectedEditId();
                NavigationManager.NavigateTo("/admsec/system", replace: true);
                return;
            }

            await LoadEditDataAsync(selectedId.Value);
        }
        else
        {
            AdmSystemState.ClearSelectedEditId();
            IdSystem = 0;
            Status = "A";
            ResetCreateFormFields();
        }
    }

    private async Task LoadEditDataAsync(int systemId)
    {
        IsLoadingInitial = true;
        try
        {
            var detailResult = await AdmSystemState.GetByIdAsync(systemId);
            if (!detailResult.Success || detailResult.Data is null)
            {
                if (detailResult.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await HandleUnauthorizedAsync();
                    return;
                }

                LoadFailed = true;
                ErrorMessage = detailResult.ErrorMessage ?? "No fue posible cargar el detalle del sistema seleccionado.";
                return;
            }

            ApplySystemToForm(detailResult.Data);
        }
        finally
        {
            IsLoadingInitial = false;
        }
    }

    private void ApplySystemToForm(SystemAdminItemDto item)
    {
        IdSystem = item.IdSystem;
        Status = string.IsNullOrWhiteSpace(item.Status) ? "A" : item.Status;
        Alias = item.Alias ?? string.Empty;
        Name = item.Name ?? string.Empty;
        var opts = item.AuthOptions ?? new List<string>();
        AuthSelf = opts.Any(o => string.Equals(o, "self", StringComparison.OrdinalIgnoreCase));
        AuthLdap = opts.Any(o => string.Equals(o, "LDAP", StringComparison.OrdinalIgnoreCase));
        AuthOidc = opts.Any(o => string.Equals(o, "OIDC", StringComparison.OrdinalIgnoreCase));
        AllowSelfRegistration = item.AllowSelfRegistration;
        IsDeactivated = !string.Equals(Status, "A", StringComparison.OrdinalIgnoreCase);
    }

    private void ResetCreateFormFields()
    {
        Alias = string.Empty;
        Name = string.Empty;
        AuthSelf = true;
        AuthLdap = false;
        AuthOidc = false;
        AllowSelfRegistration = false;
        DelDescription = string.Empty;
        _fieldErrors.Clear();
    }

    private List<string> BuildSelectedAuthOptions()
    {
        var list = new List<string>();
        if (AuthSelf) list.Add("self");
        if (AuthLdap) list.Add("LDAP");
        if (AuthOidc) list.Add("OIDC");
        return list;
    }

    protected async Task HandleSubmitAsync()
    {
        if (!SessionState.IsMicroIdSystemAdmin || !CanSubmitForm || IsSaving || IsDeactivating || IsDeactivated || LoadFailed)
        {
            return;
        }

        if ((IsEditMode && !CanModify) || (!IsEditMode && !CanCreate))
        {
            return;
        }

        SuccessMessage = null;
        ErrorMessage = null;

        if (!ValidateForm())
        {
            ErrorMessage = "Por favor corrija los campos marcados antes de continuar.";
            return;
        }

        var trimmedName = Name.Trim();
        var authOptions = BuildSelectedAuthOptions();

        IsSaving = true;
        try
        {
            if (!IsEditMode)
            {
                var createRequest = new CreateSystemRequestDto
                {
                    Alias = Alias.Trim(),
                    Name = trimmedName,
                    AuthOptions = authOptions,
                    AllowSelfRegistration = AllowSelfRegistration
                };

                var result = await AdmSystemState.CreateAsync(createRequest);
                if (!result.Success || result.Data is null)
                {
                    if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                    {
                        await HandleUnauthorizedAsync();
                        return;
                    }

                    ErrorMessage = result.ErrorMessage ?? "No fue posible crear el sistema soportado.";
                    return;
                }

                SuccessMessage = $"Sistema '{result.Data.Alias}' creado exitosamente (ID: {result.Data.IdSystem}).";
                ResetCreateFormFields();
            }
            else
            {
                var updateRequest = new UpdateSystemRequestDto
                {
                    Name = trimmedName,
                    AuthOptions = authOptions,
                    AllowSelfRegistration = AllowSelfRegistration
                };

                var result = await AdmSystemState.UpdateAsync(IdSystem, updateRequest);
                if (!result.Success || result.Data is null)
                {
                    if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                    {
                        await HandleUnauthorizedAsync();
                        return;
                    }

                    ErrorMessage = result.ErrorMessage ?? "No fue posible actualizar el sistema soportado.";
                    return;
                }

                Name = trimmedName;
                SuccessMessage = "Los cambios del sistema soportado se han guardado exitosamente.";
            }
        }
        finally
        {
            IsSaving = false;
        }
    }

    protected void RequestDeactivateConfirmation()
    {
        if (!SessionState.IsMicroIdSystemAdmin || !CanDelete || !CanShowDeactivateSection || IsSaving || IsDeactivating)
        {
            return;
        }

        _fieldErrors.Remove("DelDescription");
        ErrorMessage = null;

        if (!string.IsNullOrEmpty(DelDescription) && DelDescription.Trim().Length > MaxDelDescriptionLength)
        {
            _fieldErrors["DelDescription"] = $"El motivo de inactivación no puede exceder los {MaxDelDescriptionLength} caracteres.";
            ErrorMessage = _fieldErrors["DelDescription"];
            return;
        }

        ShowDeactivateConfirm = true;
    }

    protected void CancelDeactivateConfirmation()
    {
        ShowDeactivateConfirm = false;
        ShowExitConfirm = false;
    }

    protected async Task HandleConfirmDeactivateAsync()
    {
        if (!SessionState.IsMicroIdSystemAdmin || !CanDelete || !CanShowDeactivateSection || IsDeactivating || IdSystem <= 0)
        {
            return;
        }

        _fieldErrors.Remove("DelDescription");
        ErrorMessage = null;
        SuccessMessage = null;

        var trimmedReason = string.IsNullOrWhiteSpace(DelDescription) ? null : DelDescription.Trim();
        if (trimmedReason is { Length: > MaxDelDescriptionLength })
        {
            _fieldErrors["DelDescription"] = $"El motivo de inactivación no puede exceder los {MaxDelDescriptionLength} caracteres.";
            ErrorMessage = _fieldErrors["DelDescription"];
            ShowDeactivateConfirm = false;
            ShowExitConfirm = false;
            return;
        }

        IsDeactivating = true;
        try
        {
            var payload = trimmedReason is not null
                ? new DeactivateSystemRequestDto { DelDescription = trimmedReason }
                : null;

            var result = await AdmSystemState.DeactivateAsync(IdSystem, payload);
            if (!result.Success || result.Data is null)
            {
                if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await HandleUnauthorizedAsync();
                    return;
                }

                ShowDeactivateConfirm = false;
                ShowExitConfirm = false;
                ErrorMessage = result.ErrorMessage ?? "No fue posible inactivar el sistema soportado.";
                return;
            }

            Status = string.IsNullOrWhiteSpace(result.Data.Status) ? "I" : result.Data.Status;
            IsDeactivated = true;
            ShowDeactivateConfirm = false;
            ShowExitConfirm = false;

            SuccessMessage = $"Sistema soportado inactivado exitosamente (ID: {result.Data.IdSystem}).";
        }
        finally
        {
            IsDeactivating = false;
        }
    }

    private async Task HandleUnauthorizedAsync()
    {
        AdmSystemState.ClearSelectedEditId();
        await SecureStorage.ClearAsync();
        SessionState.ClearUser();
        NavigationManager.NavigateTo("/login", replace: true);
    }

    protected void HandleExitRequest()
    {
        if (IsSaving || IsDeactivating)
        {
            return;
        }

        if (!RequiresExitConfirmation)
        {
            ConfirmExit();
            return;
        }

        ShowExitConfirm = true;
    }

    protected void ConfirmExit()
    {
        ShowExitConfirm = false;
        AdmSystemState.ClearSelectedEditId();
        NavigationManager.NavigateTo("/admsec/system");
    }

    protected void CancelExitConfirmation() => ShowExitConfirm = false;

    protected void ClearSuccessMessage() => SuccessMessage = null;

    protected void ClearErrorMessage() => ErrorMessage = null;

    protected bool HasFieldError(string fieldName) => _fieldErrors.ContainsKey(fieldName);

    protected string? GetFieldError(string fieldName) =>
        _fieldErrors.TryGetValue(fieldName, out var message) ? message : null;

    private bool ValidateForm()
    {
        _fieldErrors.Clear();

        if (!IsEditMode)
        {
            if (string.IsNullOrWhiteSpace(Alias))
            {
                _fieldErrors["Alias"] = "El campo alias es obligatorio.";
            }
            else
            {
                var trimmedAlias = Alias.Trim();
                if (trimmedAlias.Length > MaxAliasLength)
                {
                    _fieldErrors["Alias"] = $"El campo alias no puede exceder los {MaxAliasLength} caracteres.";
                }
                else if (!AliasRegex.IsMatch(trimmedAlias))
                {
                    _fieldErrors["Alias"] = "El campo alias solo puede contener caracteres alfanuméricos, guiones y guiones bajos.";
                }
            }
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            _fieldErrors["Name"] = "El campo name es obligatorio.";
        }
        else if (Name.Trim().Length > MaxNameLength)
        {
            _fieldErrors["Name"] = $"El campo name no puede exceder los {MaxNameLength} caracteres.";
        }

        if (!AuthSelf && !AuthLdap && !AuthOidc)
        {
            _fieldErrors["AuthOptions"] = "Debe seleccionar al menos una opción de autenticación ('self', 'LDAP', 'OIDC').";
        }

        return _fieldErrors.Count == 0;
    }

    private string GetNormalizedRelativePath()
    {
        var relative = NavigationManager.ToBaseRelativePath(NavigationManager.Uri);
        var queryIndex = relative.IndexOfAny(['?', '#']);
        if (queryIndex >= 0)
        {
            relative = relative[..queryIndex];
        }

        return relative.Trim('/');
    }

    public void Dispose()
    {
        AdmSystemState.ClearSelectedEditId();
    }
}
