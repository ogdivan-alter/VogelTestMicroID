using System.Net;
using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmRole;

/// <summary>
/// Code-behind del formulario de Administración de Roles
/// para creación (/admsec/role/create) y detalle/edición/inactivación (/admsec/role/edit).
/// </summary>
public partial class AdmRoleForm : ComponentBase, IDisposable
{
    protected const int MaxCodenameLength = 100;
    protected const int MaxNameLength = 150;
    protected const int MaxDescriptionLength = 300;
    protected const int MaxDelDescriptionLength = 500;

    private const string ModuleRouteAction = "/admsec/role";

    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected NavigationManager NavigationManager { get; set; } = default!;

    [Inject]
    protected IAdmRoleStateService AdmRoleState { get; set; } = default!;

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
    protected bool IsPrivilegesModalOpen { get; private set; }

    protected string? SuccessMessage { get; private set; }
    protected string? ErrorMessage { get; private set; }

    protected int IdRole { get; private set; }
    protected int EffectiveIdSystem { get; private set; }
    protected int? SelectedTargetSystemId { get; private set; }
    protected string Status { get; private set; } = "A";
    protected string Codename { get; set; } = string.Empty;
    protected string Name { get; set; } = string.Empty;
    protected string Description { get; set; } = string.Empty;
    protected bool IsAdmin { get; set; }
    protected string DelDescription { get; set; } = string.Empty;

    private readonly Dictionary<string, string> _fieldErrors = new(StringComparer.Ordinal);
    private string? _lastInitializedRouteKey;

    private bool HasModuleAccess(PrivilegeAction action) =>
        SessionState.IsSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, action) ||
         SessionState.HasPrivilegeAccess(AdmRoleState.ModuleCodename, action));

    protected bool CanRead => HasModuleAccess(PrivilegeAction.Read);
    protected bool CanCreate => HasModuleAccess(PrivilegeAction.Create);
    protected bool CanModify => HasModuleAccess(PrivilegeAction.Modify);
    protected bool CanDelete => HasModuleAccess(PrivilegeAction.Delete);

    protected bool IsReadOnlyView => IsEditMode && !CanModify;

    protected string HeaderTitle =>
        !IsEditMode
            ? "Crear Rol"
            : (IsReadOnlyView ? "Detalle de Rol" : "Editar Rol");

    protected string PageTitleText => $"{HeaderTitle} — Vogel";

    protected string SubmitButtonText => IsEditMode ? "Guardar Cambios" : "Crear Rol";

    protected bool RequiresExitConfirmation =>
        !IsReadOnlyView && !IsDeactivated && !LoadFailed && !IsLoadingInitial && CanSubmitForm;

    protected bool IsFormDisabled => IsSaving || IsDeactivating || IsDeactivated || LoadFailed || IsReadOnlyView;

    protected bool CanSubmitForm => !LoadFailed && !IsDeactivated && (IsEditMode ? CanModify : CanCreate);

    protected bool CanShowDeactivateSection => IsEditMode && CanDelete && !IsDeactivated && !LoadFailed;

    protected bool CanShowViewPrivilegesButton =>
        IsEditMode &&
        IdRole > 0 &&
        SessionState.IsSystemAdmin &&
        CanModify &&
        !IsDeactivated &&
        !LoadFailed &&
        string.Equals(Status, "A", StringComparison.OrdinalIgnoreCase);

    protected int? TargetSystemIdForPrivileges => EffectiveIdSystem > 0 ? EffectiveIdSystem : null;

    protected bool IsRouteAuthorized =>
        SessionState.IsAuthenticated &&
        SessionState.IsSystemAdmin &&
        (string.Equals(GetNormalizedRelativePath(), "admsec/role/edit", StringComparison.OrdinalIgnoreCase)
            ? CanRead
            : CanCreate);

    protected IReadOnlyList<SystemAdminItemDto> AvailableSystems => AdmRoleState.AvailableSystems;

    protected bool CanSelectSystem =>
        SessionState.IsMicroIdSystemAdmin && !IsEditMode && AvailableSystems.Count > 0;

    protected string SelectedSystemValue
    {
        get
        {
            var effectiveId = SelectedTargetSystemId ?? EffectiveIdSystem;
            return effectiveId > 0 ? effectiveId.ToString() : string.Empty;
        }
    }

    protected string StatusDisplayText =>
        string.Equals(Status, "A", StringComparison.OrdinalIgnoreCase) ? "Activo" : "Inactivo";

    protected string SystemDisplayText
    {
        get
        {
            var code = string.IsNullOrWhiteSpace(AdmRoleState.SystemCode) ? "MICROID" : AdmRoleState.SystemCode;
            var sysId = EffectiveIdSystem > 0 ? EffectiveIdSystem : AdmRoleState.IdSystem;
            return sysId > 0 ? $"{code} (ID: {sysId})" : code;
        }
    }

    protected override async Task OnParametersSetAsync()
    {
        if (!SessionState.IsAuthenticated)
        {
            AdmRoleState.ClearSelectedEditId();
            NavigationManager.NavigateTo("/login", replace: true);
            return;
        }

        if (!SessionState.IsSystemAdmin)
        {
            AdmRoleState.ClearSelectedEditId();
            AdmRoleState.ClearCatalog();
            NavigationManager.NavigateTo("/", replace: true);
            return;
        }

        var relativePath = GetNormalizedRelativePath();
        var editRoute = string.Equals(relativePath, "admsec/role/edit", StringComparison.OrdinalIgnoreCase);

        if (!editRoute && !CanCreate)
        {
            AdmRoleState.ClearSelectedEditId();
            AdmRoleState.SetErrorMessage("No cuenta con permisos para crear roles.");
            NavigationManager.NavigateTo("/admsec/role", replace: true);
            return;
        }

        if (editRoute && !CanRead)
        {
            AdmRoleState.ClearSelectedEditId();
            AdmRoleState.SetErrorMessage("No cuenta con permisos para consultar o editar roles.");
            NavigationManager.NavigateTo("/admsec/role", replace: true);
            return;
        }

        var selectedId = editRoute ? AdmRoleState.SelectedEditId : null;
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
                AdmRoleState.ClearSelectedEditId();
                NavigationManager.NavigateTo("/admsec/role", replace: true);
                return;
            }

            await LoadEditDataAsync(selectedId.Value);
        }
        else
        {
            AdmRoleState.ClearSelectedEditId();
            await LoadCreateDataAsync();
        }
    }

    private async Task LoadCreateDataAsync()
    {
        IsLoadingInitial = true;
        try
        {
            if (SessionState.IsMicroIdSystemAdmin && AdmRoleState.AvailableSystems.Count == 0)
            {
                await AdmRoleState.LoadAvailableSystemsAsync();
            }

            if (CanRead && AdmRoleState.AllItems.Count == 0)
            {
                await AdmRoleState.LoadAsync();
            }

            IdRole = 0;
            SelectedTargetSystemId = SessionState.IsMicroIdSystemAdmin
                ? (AdmRoleState.SelectedSystemId
                   ?? (AdmRoleState.IdSystem > 0 ? AdmRoleState.IdSystem : AdmRoleState.AvailableSystems.FirstOrDefault()?.IdSystem))
                : null;
            EffectiveIdSystem = SelectedTargetSystemId ?? AdmRoleState.IdSystem;
            Status = "A";
            ResetCreateFormFields();
        }
        finally
        {
            IsLoadingInitial = false;
        }
    }

    protected void HandleTargetSystemChanged(ChangeEventArgs e)
    {
        if (!CanSelectSystem)
        {
            return;
        }

        if (int.TryParse(e.Value?.ToString(), out var parsedId) && parsedId > 0)
        {
            SelectedTargetSystemId = parsedId;
            EffectiveIdSystem = parsedId;
        }
    }

    private async Task LoadEditDataAsync(int roleId)
    {
        IsLoadingInitial = true;
        try
        {
            var detailResult = await AdmRoleState.GetByIdAsync(roleId);
            if (!detailResult.Success || detailResult.Data is null)
            {
                if (detailResult.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await HandleUnauthorizedAsync();
                    return;
                }

                LoadFailed = true;
                ErrorMessage = detailResult.ErrorMessage ?? "No fue posible cargar el detalle del rol seleccionado.";
                return;
            }

            ApplyRoleToForm(detailResult.Data);
        }
        finally
        {
            IsLoadingInitial = false;
        }
    }

    private void ApplyRoleToForm(RoleAdminItemDto item)
    {
        IdRole = item.IdRole;
        EffectiveIdSystem = item.IdSystem > 0 ? item.IdSystem : AdmRoleState.IdSystem;
        Status = string.IsNullOrWhiteSpace(item.Status) ? "A" : item.Status;
        Codename = item.Codename ?? string.Empty;
        Name = item.Name ?? string.Empty;
        Description = item.Description ?? string.Empty;
        IsAdmin = item.IsAdmin;
        IsDeactivated = !string.Equals(Status, "A", StringComparison.OrdinalIgnoreCase);
    }

    private void ResetCreateFormFields()
    {
        Codename = string.Empty;
        Name = string.Empty;
        Description = string.Empty;
        IsAdmin = false;
        DelDescription = string.Empty;
        _fieldErrors.Clear();
    }

    protected async Task HandleSubmitAsync()
    {
        if (!CanSubmitForm || IsSaving || IsDeactivating || IsDeactivated || LoadFailed)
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

        var trimmedCodename = Codename.Trim();
        var trimmedName = Name.Trim();
        var trimmedDescription = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();

        IsSaving = true;
        try
        {
            if (!IsEditMode)
            {
                var createRequest = new CreateRoleRequestDto
                {
                    IdSystem = CanSelectSystem ? SelectedTargetSystemId : null,
                    Codename = trimmedCodename,
                    Name = trimmedName,
                    Description = trimmedDescription,
                    IsAdmin = IsAdmin
                };

                var result = await AdmRoleState.CreateAsync(createRequest);
                if (!result.Success || result.Data is null)
                {
                    if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                    {
                        await HandleUnauthorizedAsync();
                        return;
                    }

                    ErrorMessage = result.ErrorMessage ?? "No fue posible crear el rol.";
                    return;
                }

                EffectiveIdSystem = result.Data.IdSystem > 0 ? result.Data.IdSystem : AdmRoleState.IdSystem;
                SuccessMessage = $"Rol creado exitosamente (ID: {result.Data.IdRole}).";
                ResetCreateFormFields();
            }
            else
            {
                var updateRequest = new UpdateRoleRequestDto
                {
                    Codename = trimmedCodename,
                    Name = trimmedName,
                    Description = trimmedDescription,
                    IsAdmin = IsAdmin
                };

                var result = await AdmRoleState.UpdateAsync(IdRole, updateRequest);
                if (!result.Success || result.Data is null)
                {
                    if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                    {
                        await HandleUnauthorizedAsync();
                        return;
                    }

                    ErrorMessage = result.ErrorMessage ?? "No fue posible actualizar el rol.";
                    return;
                }

                Codename = trimmedCodename;
                Name = trimmedName;
                Description = trimmedDescription ?? string.Empty;
                SuccessMessage = "Los cambios del rol se han guardado exitosamente.";
            }
        }
        finally
        {
            IsSaving = false;
        }
    }

    protected void RequestDeactivateConfirmation()
    {
        if (!CanDelete || !CanShowDeactivateSection || IsSaving || IsDeactivating)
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
        if (!CanDelete || !CanShowDeactivateSection || IsDeactivating || IdRole <= 0)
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
                ? new DeactivateRoleRequestDto { DelDescription = trimmedReason }
                : null;

            var result = await AdmRoleState.DeactivateAsync(IdRole, payload);
            if (!result.Success || result.Data is null)
            {
                if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await HandleUnauthorizedAsync();
                    return;
                }

                ShowDeactivateConfirm = false;
                ShowExitConfirm = false;
                ErrorMessage = result.ErrorMessage ?? "No fue posible inactivar el rol.";
                return;
            }

            Status = string.IsNullOrWhiteSpace(result.Data.Status) ? "I" : result.Data.Status;
            IsDeactivated = true;
            ShowDeactivateConfirm = false;
            ShowExitConfirm = false;

            SuccessMessage = $"Rol inactivado exitosamente (ID: {result.Data.IdRole}).";
        }
        finally
        {
            IsDeactivating = false;
        }
    }

    private async Task HandleUnauthorizedAsync()
    {
        AdmRoleState.ClearSelectedEditId();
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
        AdmRoleState.ClearSelectedEditId();
        NavigationManager.NavigateTo("/admsec/role");
    }

    protected void CancelExitConfirmation() => ShowExitConfirm = false;

    protected void ClearSuccessMessage() => SuccessMessage = null;

    protected void ClearErrorMessage() => ErrorMessage = null;

    protected void OpenPrivilegesModal()
    {
        if (!CanShowViewPrivilegesButton || IsSaving || IsDeactivating)
        {
            return;
        }

        ErrorMessage = null;
        IsPrivilegesModalOpen = true;
    }

    protected void ClosePrivilegesModal()
    {
        IsPrivilegesModalOpen = false;
    }

    protected void HandlePrivilegesSaved(string message)
    {
        IsPrivilegesModalOpen = false;
        if (!string.IsNullOrWhiteSpace(message))
        {
            SuccessMessage = message;
            ErrorMessage = null;
        }
    }

    protected bool HasFieldError(string fieldName) => _fieldErrors.ContainsKey(fieldName);

    protected string? GetFieldError(string fieldName) =>
        _fieldErrors.TryGetValue(fieldName, out var message) ? message : null;

    private bool ValidateForm()
    {
        _fieldErrors.Clear();

        if (string.IsNullOrWhiteSpace(Codename))
        {
            _fieldErrors["Codename"] = "El código es obligatorio.";
        }
        else if (Codename.Trim().Length > MaxCodenameLength)
        {
            _fieldErrors["Codename"] = $"El código no puede exceder los {MaxCodenameLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            _fieldErrors["Name"] = "El nombre es obligatorio.";
        }
        else if (Name.Trim().Length > MaxNameLength)
        {
            _fieldErrors["Name"] = $"El nombre no puede exceder los {MaxNameLength} caracteres.";
        }

        if (!string.IsNullOrWhiteSpace(Description) && Description.Trim().Length > MaxDescriptionLength)
        {
            _fieldErrors["Description"] = $"La descripción no puede exceder los {MaxDescriptionLength} caracteres.";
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
        AdmRoleState.ClearSelectedEditId();
    }
}
