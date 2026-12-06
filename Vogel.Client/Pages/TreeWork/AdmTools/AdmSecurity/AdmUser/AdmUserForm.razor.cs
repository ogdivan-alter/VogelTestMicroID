using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmUser;

/// <summary>
/// Code-behind del formulario de Administración de Usuarios
/// para creación/asociación predictiva (/admsec/user/create) y detalle/edición/desasociación (/admsec/user/edit).
/// El campo de contraseña solo se expone al crear un usuario nuevo con sysauth = 'self' y se limpia de memoria tras el envío.
/// </summary>
public partial class AdmUserForm : ComponentBase, IDisposable
{
    protected const int MaxUsernameLength = 100;
    protected const int MaxPasswordLength = 128;
    protected const int MaxAliasLength = 50;
    protected const int MaxFirstNameLength = 100;
    protected const int MaxLastNameLength = 100;
    protected const int MaxEmailLength = 150;
    protected const int MaxAvatarLength = 500;
    protected const int MaxDelDescriptionLength = 500;
    protected const int MaxPredictiveItems = 5;

    private const int PredictiveDebounceMs = 250;
    private const string ModuleRouteAction = "/admsec/user";
    private static readonly EmailAddressAttribute EmailValidator = new();

    private static readonly HashSet<string> AllowedSysauthMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "self",
        "LDAP",
        "OIDC"
    };

    private static readonly HashSet<string> AllowedMfaModes = new(StringComparer.OrdinalIgnoreCase)
    {
        "NO",
        "TOTP",
        "EMAIL"
    };

    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected NavigationManager NavigationManager { get; set; } = default!;

    [Inject]
    protected IAdmUserStateService AdmUserState { get; set; } = default!;

    [Inject]
    protected ISecureSessionStorageService SecureStorage { get; set; } = default!;

    protected bool IsEditMode { get; private set; }
    protected bool IsLoadingInitial { get; private set; }
    protected bool IsSaving { get; private set; }
    protected bool IsDeactivating { get; private set; }
    protected bool IsDeactivated { get; private set; }
    protected bool LoadFailed { get; private set; }
    protected bool ShowDeactivateConfirm { get; private set; }
    protected bool ShowReactivateConfirm { get; private set; }
    protected bool ShowExitConfirm { get; private set; }
    protected bool IsSystemsModalOpen { get; private set; }
    protected bool IsRolesModalOpen { get; private set; }

    protected string? SuccessMessage { get; private set; }
    protected string? ErrorMessage { get; private set; }

    protected int IdUser { get; private set; }
    protected int? SelectedExistingUserId { get; private set; }
    protected string SelectedExistingStatus { get; private set; } = "A";
    protected string Status { get; private set; } = "A";

    protected List<UserSearchItemDto> PredictiveResults { get; private set; } = new();
    protected bool IsSearchingUsers { get; private set; }
    protected bool ShowPredictiveDropdown { get; private set; }

    protected string Username { get; set; } = string.Empty;
    protected string Password { get; set; } = string.Empty;
    protected string Sysauth { get; set; } = "self";
    protected string Mfa { get; set; } = "NO";
    protected string FirstName { get; set; } = string.Empty;
    protected string LastName { get; set; } = string.Empty;
    protected string Email { get; set; } = string.Empty;
    protected string Alias { get; set; } = string.Empty;
    protected string Avatar { get; set; } = string.Empty;
    protected string DelDescription { get; set; } = string.Empty;

    private readonly Dictionary<string, string> _fieldErrors = new(StringComparer.Ordinal);
    private HashSet<int> _pendingCreateSystemIds = new();
    private HashSet<int> _pendingCreateRoleIds = new();
    private CancellationTokenSource? _searchCts;
    private string? _lastInitializedRouteKey;

    private bool HasModuleAccess(PrivilegeAction action) =>
        SessionState.IsSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, action) ||
         SessionState.HasPrivilegeAccess(AdmUserState.ModuleCodename, action));

    protected bool CanRead => HasModuleAccess(PrivilegeAction.Read);
    protected bool CanCreate => HasModuleAccess(PrivilegeAction.Create);
    protected bool CanModify => HasModuleAccess(PrivilegeAction.Modify);
    protected bool CanDelete => HasModuleAccess(PrivilegeAction.Delete);

    protected bool IsExistingUserSelected => !IsEditMode && SelectedExistingUserId is > 0;

    protected int EffectiveUserId => IsEditMode ? IdUser : (SelectedExistingUserId ?? 0);

    protected bool IsUsernameLocked => IsEditMode || IsExistingUserSelected;

    protected bool IsReadOnlyView => IsEditMode && !CanModify;

    protected bool ShouldShowPasswordField =>
        !IsEditMode && !IsExistingUserSelected && string.Equals(Sysauth, "self", StringComparison.OrdinalIgnoreCase);

    protected bool IsPredictiveDropdownVisible =>
        !IsEditMode &&
        !IsExistingUserSelected &&
        ShowPredictiveDropdown &&
        (IsSearchingUsers || PredictiveResults.Count > 0);

    protected string HeaderTitle =>
        IsEditMode
            ? (IsReadOnlyView ? "Detalle de Usuario" : "Editar Usuario")
            : (IsExistingUserSelected ? "Asociar Usuario Existente" : "Crear Usuario");

    protected string PageTitleText => $"{HeaderTitle} — Vogel";

    protected string SubmitButtonText =>
        IsEditMode
            ? "Guardar Cambios"
            : (IsExistingUserSelected ? "Asociar y Guardar" : "Crear Usuario");

    protected bool RequiresExitConfirmation =>
        !IsReadOnlyView && !IsDeactivated && !LoadFailed && !IsLoadingInitial && CanSubmitForm;

    protected bool IsFormDisabled => IsSaving || IsDeactivating || IsDeactivated || LoadFailed || IsReadOnlyView;

    protected bool CanSubmitForm => !LoadFailed && !IsDeactivated && (IsEditMode ? CanModify : CanCreate);

    protected bool CanShowDeactivateSection => IsEditMode && CanDelete && !IsDeactivated && !LoadFailed;

    protected bool CanShowViewSystemsButton =>
        SessionState.IsMicroIdSystemAdmin &&
        string.Equals(AdmUserState.SystemCode, "MICROID", StringComparison.OrdinalIgnoreCase) &&
        !LoadFailed &&
        !IsDeactivated;

    protected bool CanModifySystemsModal => EffectiveUserId > 0 ? CanModify : CanCreate;

    protected IReadOnlyCollection<int> PendingCreateSystemIds => _pendingCreateSystemIds;

    protected string ViewSystemsButtonText =>
        !IsEditMode && !IsExistingUserSelected && _pendingCreateSystemIds.Count > 0
            ? $"Ver Sistemas ({_pendingCreateSystemIds.Count})"
            : "Ver Sistemas";

    protected bool CanShowViewRolesButton =>
        SessionState.IsSystemAdmin &&
        !LoadFailed &&
        !IsDeactivated &&
        !IsReadOnlyView &&
        (IsEditMode ? CanModify : CanCreate);

    protected int RolesModalUserId => IsEditMode ? IdUser : 0;

    protected bool CanModifyRolesModal => IsEditMode ? CanModify : CanCreate;

    protected IReadOnlyCollection<int> PendingCreateRoleIds => _pendingCreateRoleIds;

    protected string ViewRolesButtonText =>
        !IsEditMode && _pendingCreateRoleIds.Count > 0
            ? $"Ver Roles ({_pendingCreateRoleIds.Count})"
            : "Ver Roles";

    protected bool IsRouteAuthorized =>
        SessionState.IsAuthenticated &&
        SessionState.IsSystemAdmin &&
        (string.Equals(GetNormalizedRelativePath(), "admsec/user/edit", StringComparison.OrdinalIgnoreCase)
            ? CanRead
            : CanCreate);

    protected string StatusDisplayText =>
        string.Equals(Status, "A", StringComparison.OrdinalIgnoreCase) ? "Activo" : "Inactivo";

    protected override async Task OnParametersSetAsync()
    {
        if (!SessionState.IsAuthenticated)
        {
            Password = string.Empty;
            AdmUserState.ClearSelectedEditId();
            NavigationManager.NavigateTo("/login", replace: true);
            return;
        }

        if (!SessionState.IsSystemAdmin)
        {
            Password = string.Empty;
            AdmUserState.ClearSelectedEditId();
            AdmUserState.ClearCatalog();
            NavigationManager.NavigateTo("/", replace: true);
            return;
        }

        var relativePath = GetNormalizedRelativePath();
        var editRoute = string.Equals(relativePath, "admsec/user/edit", StringComparison.OrdinalIgnoreCase);

        if (!editRoute && !CanCreate)
        {
            Password = string.Empty;
            AdmUserState.ClearSelectedEditId();
            AdmUserState.SetErrorMessage("No cuenta con permisos para crear usuarios.");
            NavigationManager.NavigateTo("/admsec/user", replace: true);
            return;
        }

        if (editRoute && !CanRead)
        {
            Password = string.Empty;
            AdmUserState.ClearSelectedEditId();
            AdmUserState.SetErrorMessage("No cuenta con permisos para consultar o editar usuarios.");
            NavigationManager.NavigateTo("/admsec/user", replace: true);
            return;
        }

        var selectedId = editRoute ? AdmUserState.SelectedEditId : null;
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
        ShowReactivateConfirm = false;
        ShowExitConfirm = false;
        IsSystemsModalOpen = false;
        IsRolesModalOpen = false;
        DelDescription = string.Empty;
        Password = string.Empty;
        LoadFailed = false;
        IsDeactivated = false;
        CancelPendingSearch();
        PredictiveResults = new List<UserSearchItemDto>();
        ShowPredictiveDropdown = false;

        if (IsEditMode)
        {
            if (!selectedId.HasValue || selectedId.Value <= 0)
            {
                AdmUserState.ClearSelectedEditId();
                NavigationManager.NavigateTo("/admsec/user", replace: true);
                return;
            }

            await LoadEditDataAsync(selectedId.Value);
        }
        else
        {
            AdmUserState.ClearSelectedEditId();
            await LoadCreateDataAsync();
        }
    }

    protected async Task HandleUsernameInputAsync(ChangeEventArgs e)
    {
        if (IsUsernameLocked || IsFormDisabled)
        {
            return;
        }

        Username = e.Value?.ToString() ?? string.Empty;
        _fieldErrors.Remove("Username");
        ShowReactivateConfirm = false;

        CancelPendingSearch();

        var term = Username.Trim();
        if (string.IsNullOrEmpty(term))
        {
            PredictiveResults = new List<UserSearchItemDto>();
            ShowPredictiveDropdown = false;
            IsSearchingUsers = false;
            return;
        }

        var cts = new CancellationTokenSource();
        _searchCts = cts;
        IsSearchingUsers = true;
        ShowPredictiveDropdown = true;

        try
        {
            await Task.Delay(PredictiveDebounceMs, cts.Token);

            var result = await AdmUserState.SearchGlobalUsersAsync(term, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (!result.Success)
            {
                if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await HandleUnauthorizedAsync();
                    return;
                }

                PredictiveResults = new List<UserSearchItemDto>();
                ShowPredictiveDropdown = false;
                return;
            }

            PredictiveResults = (result.Data?.Items ?? new List<UserSearchItemDto>())
                .Take(MaxPredictiveItems)
                .ToList();
            ShowPredictiveDropdown = PredictiveResults.Count > 0;
        }
        catch (OperationCanceledException)
        {
            // Búsqueda cancelada por nueva digitación o cierre del componente.
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts))
            {
                IsSearchingUsers = false;
            }
        }
    }

    protected void HandleUsernameFocus()
    {
        if (!IsUsernameLocked && PredictiveResults.Count > 0)
        {
            ShowPredictiveDropdown = true;
        }
    }

    protected static bool IsInactiveSearchItem(UserSearchItemDto item) =>
        item is not null && !string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase);

    protected static string FormatSearchItemMeta(UserSearchItemDto item)
    {
        var fullName = $"{item.FirstName} {item.LastName}".Trim();
        if (!string.IsNullOrWhiteSpace(fullName) && !string.IsNullOrWhiteSpace(item.Email))
        {
            return $"{fullName} · {item.Email}";
        }

        return !string.IsNullOrWhiteSpace(fullName) ? fullName : (item.Email ?? string.Empty);
    }

    protected void SelectExistingUser(UserSearchItemDto item)
    {
        if (item is null || item.IdUser <= 0 || IsEditMode)
        {
            return;
        }

        CancelPendingSearch();
        ShowPredictiveDropdown = false;
        PredictiveResults = new List<UserSearchItemDto>();
        IsSearchingUsers = false;
        ShowReactivateConfirm = false;
        _pendingCreateSystemIds.Clear();
        ErrorMessage = null;
        SuccessMessage = null;
        _fieldErrors.Clear();

        SelectedExistingUserId = item.IdUser;
        SelectedExistingStatus = string.IsNullOrWhiteSpace(item.Status) ? "A" : item.Status;
        Status = SelectedExistingStatus;

        Username = item.Username ?? string.Empty;
        Password = string.Empty;
        Sysauth = string.IsNullOrWhiteSpace(item.Sysauth) ? "self" : item.Sysauth;
        Mfa = string.IsNullOrWhiteSpace(item.Mfa) ? "NO" : item.Mfa;
        FirstName = item.FirstName ?? string.Empty;
        LastName = item.LastName ?? string.Empty;
        Email = item.Email ?? string.Empty;
        Alias = item.Alias ?? string.Empty;
        Avatar = item.Avatar ?? string.Empty;
    }

    protected void ClearSelectedExistingUser()
    {
        if (IsEditMode || IsFormDisabled)
        {
            return;
        }

        CancelPendingSearch();
        IsSystemsModalOpen = false;
        IsRolesModalOpen = false;
        ShowReactivateConfirm = false;
        ErrorMessage = null;
        SuccessMessage = null;
        ResetCreateFormFields();
    }

    protected void HandleSysauthChanged(ChangeEventArgs e)
    {
        var newValue = e.Value?.ToString() ?? "self";
        Sysauth = newValue;
        if (!string.Equals(Sysauth, "self", StringComparison.OrdinalIgnoreCase))
        {
            Password = string.Empty;
            _fieldErrors.Remove("Password");
        }
    }

    private async Task LoadCreateDataAsync()
    {
        IsLoadingInitial = true;
        try
        {
            if (CanRead && (AdmUserState.AllItems.Count == 0 || string.IsNullOrWhiteSpace(AdmUserState.SystemCode)))
            {
                await AdmUserState.LoadAsync();
            }

            IdUser = 0;
            ResetCreateFormFields();
        }
        finally
        {
            IsLoadingInitial = false;
        }
    }

    private async Task LoadEditDataAsync(int userId)
    {
        IsLoadingInitial = true;
        try
        {
            var detailResult = await AdmUserState.GetByIdAsync(userId);
            if (!detailResult.Success || detailResult.Data is null)
            {
                if (detailResult.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await HandleUnauthorizedAsync();
                    return;
                }

                LoadFailed = true;
                ErrorMessage = detailResult.ErrorMessage ?? "No fue posible cargar el detalle del usuario seleccionado.";
                return;
            }

            ApplyUserToForm(detailResult.Data);
        }
        finally
        {
            IsLoadingInitial = false;
        }
    }

    private void ApplyUserToForm(UserAdminItemDto item)
    {
        IdUser = item.IdUser;
        SelectedExistingUserId = null;
        SelectedExistingStatus = "A";
        Status = string.IsNullOrWhiteSpace(item.Status) ? "A" : item.Status;
        Username = item.Username ?? string.Empty;
        Password = string.Empty;
        Sysauth = string.IsNullOrWhiteSpace(item.Sysauth) ? "self" : item.Sysauth;
        Mfa = string.IsNullOrWhiteSpace(item.Mfa) ? "NO" : item.Mfa;
        FirstName = item.FirstName ?? string.Empty;
        LastName = item.LastName ?? string.Empty;
        Email = item.Email ?? string.Empty;
        Alias = item.Alias ?? string.Empty;
        Avatar = item.Avatar ?? string.Empty;
        IsDeactivated = !string.Equals(Status, "A", StringComparison.OrdinalIgnoreCase);
    }

    private void ResetCreateFormFields()
    {
        SelectedExistingUserId = null;
        SelectedExistingStatus = "A";
        Status = "A";
        Username = string.Empty;
        Password = string.Empty;
        Sysauth = "self";
        Mfa = "NO";
        FirstName = string.Empty;
        LastName = string.Empty;
        Email = string.Empty;
        Alias = string.Empty;
        Avatar = string.Empty;
        DelDescription = string.Empty;
        PredictiveResults = new List<UserSearchItemDto>();
        ShowPredictiveDropdown = false;
        ShowReactivateConfirm = false;
        _pendingCreateSystemIds.Clear();
        _pendingCreateRoleIds.Clear();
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
        ShowPredictiveDropdown = false;

        if (!ValidateForm())
        {
            ErrorMessage = "Por favor corrija los campos marcados antes de continuar.";
            return;
        }

        // Usuario existente seleccionado desde el autocompletado predictivo
        if (IsExistingUserSelected)
        {
            if (!string.Equals(SelectedExistingStatus, "A", StringComparison.OrdinalIgnoreCase))
            {
                ShowReactivateConfirm = true;
                return;
            }

            await ExecuteEnrollExistingUserAsync(confirmReactivate: false);
            return;
        }

        var trimmedFirstName = FirstName.Trim();
        var trimmedLastName = string.IsNullOrWhiteSpace(LastName) ? null : LastName.Trim();
        var trimmedEmail = Email.Trim();
        var trimmedAlias = string.IsNullOrWhiteSpace(Alias) ? null : Alias.Trim();
        var trimmedAvatar = string.IsNullOrWhiteSpace(Avatar) ? null : Avatar.Trim();
        var passwordSnapshot = ShouldShowPasswordField ? Password : null;

        IsSaving = true;
        try
        {
            // Limpiar inmediatamente la propiedad enlazada en memoria
            Password = string.Empty;

            if (!IsEditMode)
            {
                var createRequest = new CreateUserRequestDto
                {
                    Username = Username.Trim(),
                    Password = passwordSnapshot,
                    Sysauth = Sysauth.Trim(),
                    Mfa = Mfa.Trim(),
                    FirstName = trimmedFirstName,
                    LastName = trimmedLastName,
                    Email = trimmedEmail,
                    Alias = trimmedAlias,
                    Avatar = trimmedAvatar,
                    SystemIds = CanShowViewSystemsButton && _pendingCreateSystemIds.Count > 0
                        ? _pendingCreateSystemIds.OrderBy(id => id).ToList()
                        : null
                };

                var result = await AdmUserState.CreateAsync(createRequest);
                createRequest.Password = null;

                if (!result.Success || result.Data is null)
                {
                    if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                    {
                        await HandleUnauthorizedAsync();
                        return;
                    }

                    ErrorMessage = result.ErrorMessage ?? "No fue posible crear el usuario.";
                    return;
                }

                var baseSuccessMessage = $"Usuario '{result.Data.Username}' creado y vinculado exitosamente (ID: {result.Data.IdUser}).";
                await AssignPendingRolesAfterCreateAsync(result.Data.IdUser, baseSuccessMessage);
                ResetCreateFormFields();
            }
            else
            {
                var updateRequest = new UpdateUserRequestDto
                {
                    Sysauth = Sysauth.Trim(),
                    Mfa = Mfa.Trim(),
                    FirstName = trimmedFirstName,
                    LastName = trimmedLastName,
                    Email = trimmedEmail,
                    Alias = trimmedAlias,
                    Avatar = trimmedAvatar
                };

                var result = await AdmUserState.UpdateAsync(IdUser, updateRequest);
                if (!result.Success || result.Data is null)
                {
                    if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                    {
                        await HandleUnauthorizedAsync();
                        return;
                    }

                    ErrorMessage = result.ErrorMessage ?? "No fue posible actualizar el usuario.";
                    return;
                }

                FirstName = trimmedFirstName;
                LastName = trimmedLastName ?? string.Empty;
                Email = trimmedEmail;
                Alias = trimmedAlias ?? Username;
                Avatar = trimmedAvatar ?? string.Empty;
                SuccessMessage = "Los cambios del usuario se han guardado exitosamente.";
            }
        }
        finally
        {
            passwordSnapshot = null;
            Password = string.Empty;
            IsSaving = false;
        }
    }

    protected async Task HandleConfirmReactivateAndEnrollAsync()
    {
        if (!IsExistingUserSelected || IsSaving || !CanCreate)
        {
            return;
        }

        if (!ValidateForm())
        {
            ShowReactivateConfirm = false;
            ErrorMessage = "Por favor corrija los campos marcados antes de continuar.";
            return;
        }

        await ExecuteEnrollExistingUserAsync(confirmReactivate: true);
    }

    protected void CancelReactivateConfirmation()
    {
        ShowReactivateConfirm = false;
    }

    private async Task ExecuteEnrollExistingUserAsync(bool confirmReactivate)
    {
        var targetUserId = SelectedExistingUserId ?? 0;
        if (targetUserId <= 0)
        {
            return;
        }

        var trimmedFirstName = FirstName.Trim();
        var trimmedLastName = string.IsNullOrWhiteSpace(LastName) ? null : LastName.Trim();
        var trimmedEmail = Email.Trim();
        var trimmedAlias = string.IsNullOrWhiteSpace(Alias) ? null : Alias.Trim();
        var trimmedAvatar = string.IsNullOrWhiteSpace(Avatar) ? null : Avatar.Trim();

        IsSaving = true;
        try
        {
            var enrollRequest = new EnrollExistingUserRequestDto
            {
                Sysauth = Sysauth.Trim(),
                Mfa = Mfa.Trim(),
                FirstName = trimmedFirstName,
                LastName = trimmedLastName,
                Email = trimmedEmail,
                Alias = trimmedAlias,
                Avatar = trimmedAvatar,
                ConfirmReactivate = confirmReactivate
            };

            var result = await AdmUserState.EnrollExistingUserAsync(targetUserId, enrollRequest);
            if (!result.Success || result.Data is null)
            {
                if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await HandleUnauthorizedAsync();
                    return;
                }

                ShowReactivateConfirm = false;
                ErrorMessage = result.ErrorMessage ?? "No fue posible asociar el usuario al sistema actual.";
                return;
            }

            var enrolledUsername = Username;
            ShowReactivateConfirm = false;
            var baseSuccessMessage = result.Data.Reactivated
                ? $"Usuario '{enrolledUsername}' reactivado, actualizado y asociado exitosamente al sistema actual (ID: {result.Data.IdUser})."
                : $"Usuario '{enrolledUsername}' actualizado y asociado exitosamente al sistema actual (ID: {result.Data.IdUser}).";
            await AssignPendingRolesAfterCreateAsync(result.Data.IdUser, baseSuccessMessage);
            ResetCreateFormFields();
        }
        finally
        {
            IsSaving = false;
        }
    }

    protected void OpenSystemsModal()
    {
        if (!CanShowViewSystemsButton || IsSaving || IsDeactivating)
        {
            return;
        }

        ErrorMessage = null;
        IsSystemsModalOpen = true;
    }

    protected void CloseSystemsModal()
    {
        IsSystemsModalOpen = false;
        IsRolesModalOpen = false;
    }

    protected void HandleSystemsSaved(string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            SuccessMessage = message;
            ErrorMessage = null;
        }
    }

    protected void HandleDraftSystemsConfirmed(IReadOnlyCollection<int> selectedSystemIds)
    {
        _pendingCreateSystemIds = selectedSystemIds is null
            ? new HashSet<int>()
            : new HashSet<int>(selectedSystemIds.Where(id => id > 0));
    }

    protected void OpenRolesModal()
    {
        if (!CanShowViewRolesButton || IsSaving || IsDeactivating)
        {
            return;
        }

        ErrorMessage = null;
        IsRolesModalOpen = true;
    }

    protected void CloseRolesModal()
    {
        IsRolesModalOpen = false;
    }

    protected void HandleRolesSaved(string message)
    {
        IsRolesModalOpen = false;
        if (!string.IsNullOrWhiteSpace(message))
        {
            SuccessMessage = message;
            ErrorMessage = null;
        }
    }

    protected void HandleDraftRolesConfirmed(IReadOnlyCollection<int> selectedRoleIds)
    {
        _pendingCreateRoleIds = selectedRoleIds is null
            ? new HashSet<int>()
            : new HashSet<int>(selectedRoleIds.Where(id => id > 0));
        IsRolesModalOpen = false;
    }

    private async Task AssignPendingRolesAfterCreateAsync(int idUser, string baseSuccessMessage)
    {
        if (!CanShowViewRolesButton || _pendingCreateRoleIds.Count == 0)
        {
            SuccessMessage = baseSuccessMessage;
            return;
        }

        var roleSyncResult = await AdmUserState.SyncUserRolesAsync(
            idUser,
            new SyncUserRolesRequestDto
            {
                AssociateRoleIds = _pendingCreateRoleIds.OrderBy(id => id).ToList()
            });

        if (!roleSyncResult.Success)
        {
            if (roleSyncResult.StatusCode == (int)HttpStatusCode.Unauthorized)
            {
                await HandleUnauthorizedAsync();
                return;
            }

            SuccessMessage = baseSuccessMessage;
            ErrorMessage = $"El usuario (ID: {idUser}) fue guardado, pero falló la asignación inicial de roles: {roleSyncResult.ErrorMessage ?? "Error inesperado."}";
            return;
        }

        SuccessMessage = $"{baseSuccessMessage} Roles asignados: {roleSyncResult.Data?.AddedCount ?? _pendingCreateRoleIds.Count}.";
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
            _fieldErrors["DelDescription"] = $"El motivo de desasociación no puede exceder los {MaxDelDescriptionLength} caracteres.";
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
        if (!CanDelete || !CanShowDeactivateSection || IsDeactivating || IdUser <= 0)
        {
            return;
        }

        _fieldErrors.Remove("DelDescription");
        ErrorMessage = null;
        SuccessMessage = null;

        var trimmedReason = string.IsNullOrWhiteSpace(DelDescription) ? null : DelDescription.Trim();
        if (trimmedReason is { Length: > MaxDelDescriptionLength })
        {
            _fieldErrors["DelDescription"] = $"El motivo de desasociación no puede exceder los {MaxDelDescriptionLength} caracteres.";
            ErrorMessage = _fieldErrors["DelDescription"];
            ShowDeactivateConfirm = false;
            ShowExitConfirm = false;
            return;
        }

        IsDeactivating = true;
        try
        {
            var payload = trimmedReason is not null
                ? new DeactivateUserRequestDto { DelDescription = trimmedReason }
                : null;

            var result = await AdmUserState.DeactivateAsync(IdUser, payload);
            if (!result.Success || result.Data is null)
            {
                if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await HandleUnauthorizedAsync();
                    return;
                }

                ShowDeactivateConfirm = false;
                ShowExitConfirm = false;
                ErrorMessage = result.ErrorMessage ?? "No fue posible desasociar el usuario del sistema actual.";
                return;
            }

            IsDeactivated = true;
            IsSystemsModalOpen = false;
        IsRolesModalOpen = false;
            ShowDeactivateConfirm = false;
            ShowExitConfirm = false;

            SuccessMessage = $"Usuario desasociado exitosamente del sistema actual (ID: {result.Data.IdUser}).";
        }
        finally
        {
            IsDeactivating = false;
        }
    }

    private async Task HandleUnauthorizedAsync()
    {
        Password = string.Empty;
        IsSystemsModalOpen = false;
        IsRolesModalOpen = false;
        CancelPendingSearch();
        AdmUserState.ClearSelectedEditId();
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
        Password = string.Empty;
        ShowExitConfirm = false;
        IsSystemsModalOpen = false;
        IsRolesModalOpen = false;
        CancelPendingSearch();
        AdmUserState.ClearSelectedEditId();
        NavigationManager.NavigateTo("/admsec/user");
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

        if (!IsEditMode && !IsExistingUserSelected)
        {
            if (string.IsNullOrWhiteSpace(Username))
            {
                _fieldErrors["Username"] = "El nombre de usuario es obligatorio.";
            }
            else if (Username.Trim().Length > MaxUsernameLength)
            {
                _fieldErrors["Username"] = $"El nombre de usuario no puede exceder los {MaxUsernameLength} caracteres.";
            }
        }

        if (string.IsNullOrWhiteSpace(Sysauth) || !AllowedSysauthMethods.Contains(Sysauth.Trim()))
        {
            _fieldErrors["Sysauth"] = "Seleccione un método de autenticación válido (Interna, Directorio Activo o Proveedor Externo).";
        }
        else if (ShouldShowPasswordField)
        {
            if (string.IsNullOrWhiteSpace(Password))
            {
                _fieldErrors["Password"] = "La contraseña inicial es obligatoria para la autenticación interna.";
            }
            else if (Password.Length > MaxPasswordLength)
            {
                _fieldErrors["Password"] = $"La contraseña no puede exceder los {MaxPasswordLength} caracteres.";
            }
        }

        if (string.IsNullOrWhiteSpace(Mfa) || !AllowedMfaModes.Contains(Mfa.Trim()))
        {
            _fieldErrors["Mfa"] = "Seleccione una opción válida de verificación en dos pasos.";
        }

        if (string.IsNullOrWhiteSpace(FirstName))
        {
            _fieldErrors["FirstName"] = "El nombre es obligatorio.";
        }
        else if (FirstName.Trim().Length > MaxFirstNameLength)
        {
            _fieldErrors["FirstName"] = $"El nombre no puede exceder los {MaxFirstNameLength} caracteres.";
        }

        if (!string.IsNullOrWhiteSpace(LastName) && LastName.Trim().Length > MaxLastNameLength)
        {
            _fieldErrors["LastName"] = $"El apellido no puede exceder los {MaxLastNameLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(Email))
        {
            _fieldErrors["Email"] = "El correo electrónico es obligatorio.";
        }
        else if (Email.Trim().Length > MaxEmailLength)
        {
            _fieldErrors["Email"] = $"El correo electrónico no puede exceder los {MaxEmailLength} caracteres.";
        }
        else if (!EmailValidator.IsValid(Email.Trim()))
        {
            _fieldErrors["Email"] = "Ingrese una dirección de correo electrónico válida.";
        }

        if (!string.IsNullOrWhiteSpace(Alias) && Alias.Trim().Length > MaxAliasLength)
        {
            _fieldErrors["Alias"] = $"El alias no puede exceder los {MaxAliasLength} caracteres.";
        }

        if (!string.IsNullOrWhiteSpace(Avatar))
        {
            if (Avatar.Trim().Length > MaxAvatarLength)
            {
                _fieldErrors["Avatar"] = $"El avatar no puede exceder los {MaxAvatarLength} caracteres.";
            }
            else if (!UserAvatarValidator.IsValid(Avatar))
            {
                _fieldErrors["Avatar"] = UserAvatarValidator.InvalidAvatarMessage;
            }
        }

        return _fieldErrors.Count == 0;
    }

    private void CancelPendingSearch()
    {
        if (_searchCts is null)
        {
            return;
        }

        try
        {
            _searchCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Ignorar si ya fue liberado.
        }
        finally
        {
            _searchCts.Dispose();
            _searchCts = null;
        }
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
        Password = string.Empty;
        CancelPendingSearch();
        AdmUserState.ClearSelectedEditId();
    }
}
