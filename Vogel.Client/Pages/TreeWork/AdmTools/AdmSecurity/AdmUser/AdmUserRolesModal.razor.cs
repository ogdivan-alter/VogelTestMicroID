using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmUser;

/// <summary>
/// Code-behind del diálogo flotante "Ver Roles" para administrar la asignación
/// de roles activos del sistema actual a un usuario. Los cambios se confirman al pulsar "Aceptar cambios".
/// </summary>
public partial class AdmUserRolesModal : ComponentBase
{
    [Inject]
    protected IAdmUserStateService AdmUserState { get; set; } = default!;

    [Parameter]
    public int IdUser { get; set; }

    [Parameter]
    public string Username { get; set; } = string.Empty;

    [Parameter]
    public bool CanModify { get; set; }

    [Parameter]
    public IReadOnlyCollection<int>? PreselectedRoleIds { get; set; }

    [Parameter]
    public EventCallback<IReadOnlyCollection<int>> OnDraftSelectionConfirmed { get; set; }

    [Parameter]
    public EventCallback OnClose { get; set; }

    [Parameter]
    public EventCallback OnUnauthorized { get; set; }

    [Parameter]
    public EventCallback<string> OnSaved { get; set; }

    private readonly HashSet<int> _initialAssignedIds = new();
    private readonly HashSet<int> _selectedAssignedIds = new();
    private readonly HashSet<int> _selectedAvailableIds = new();

    private List<UserRoleAssignmentItemDto> _assignedRoles = new();
    private List<UserRoleAssignmentItemDto> _availableRoles = new();
    private bool _hasLoaded;
    private int _loadedUserId;

    private bool IsCreateDraftMode => IdUser <= 0;

    protected string HeaderSubtitle =>
        !string.IsNullOrWhiteSpace(Username)
            ? Username
            : (IsCreateDraftMode ? "Nuevo usuario" : string.Empty);

    protected bool IsLoading { get; private set; }
    protected bool IsSaving { get; private set; }
    protected string? ErrorMessage { get; private set; }
    protected string AssignedFilter { get; private set; } = string.Empty;
    protected string AvailableFilter { get; private set; } = string.Empty;

    protected int AssignedRolesCount => _assignedRoles.Count;
    protected int AvailableRolesCount => _availableRoles.Count;

    protected IReadOnlyList<UserRoleAssignmentItemDto> FilteredAssignedRoles =>
        FilterAndOrder(_assignedRoles, AssignedFilter);

    protected IReadOnlyList<UserRoleAssignmentItemDto> FilteredAvailableRoles =>
        FilterAndOrder(_availableRoles, AvailableFilter);

    private List<int> PendingAssociateIds =>
        _assignedRoles
            .Select(r => r.IdRole)
            .Where(id => !_initialAssignedIds.Contains(id))
            .Distinct()
            .ToList();

    private List<int> PendingDisassociateIds =>
        _initialAssignedIds
            .Where(id => _assignedRoles.All(r => r.IdRole != id))
            .Distinct()
            .ToList();

    protected bool HasPendingChanges =>
        PendingAssociateIds.Count > 0 || PendingDisassociateIds.Count > 0;

    protected string PendingSummaryText
    {
        get
        {
            var toAdd = PendingAssociateIds.Count;
            var toRemove = PendingDisassociateIds.Count;
            var parts = new List<string>(2);
            if (toAdd > 0)
            {
                parts.Add($"+{toAdd} a asignar");
            }
            if (toRemove > 0)
            {
                parts.Add($"-{toRemove} a desasignar");
            }

            return string.Join(" / ", parts);
        }
    }

    protected bool CanAssociateSelected =>
        CanModify && !IsLoading && !IsSaving && _selectedAvailableIds.Count > 0;

    protected bool CanDisassociateSelected =>
        CanModify && !IsLoading && !IsSaving && _selectedAssignedIds.Count > 0;

    protected bool CanAcceptChanges =>
        CanModify && !IsLoading && !IsSaving && HasPendingChanges;

    protected override async Task OnParametersSetAsync()
    {
        if (_hasLoaded && _loadedUserId == IdUser)
        {
            return;
        }

        _hasLoaded = true;
        _loadedUserId = IdUser;

        if (IsCreateDraftMode)
        {
            await LoadAssignableRolesForDraftAsync();
        }
        else
        {
            await LoadUserRolesAsync();
        }
    }

    private async Task LoadAssignableRolesForDraftAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        _selectedAssignedIds.Clear();
        _selectedAvailableIds.Clear();
        AssignedFilter = string.Empty;
        AvailableFilter = string.Empty;

        try
        {
            var result = await AdmUserState.GetAssignableRolesAsync();
            if (!result.Success || result.Data is null)
            {
                if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await OnUnauthorized.InvokeAsync();
                    return;
                }

                _assignedRoles = new List<UserRoleAssignmentItemDto>();
                _availableRoles = new List<UserRoleAssignmentItemDto>();
                _initialAssignedIds.Clear();
                ErrorMessage = result.ErrorMessage ?? "No fue posible consultar los roles activos disponibles del sistema.";
                return;
            }

            var preselected = PreselectedRoleIds is not null
                ? new HashSet<int>(PreselectedRoleIds.Where(id => id > 0))
                : new HashSet<int>();

            var assigned = result.Data.Where(r => preselected.Contains(r.IdRole)).ToList();
            var available = result.Data.Where(r => !preselected.Contains(r.IdRole)).ToList();
            ApplyRolesPayload(assigned, available);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadUserRolesAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        _selectedAssignedIds.Clear();
        _selectedAvailableIds.Clear();
        AssignedFilter = string.Empty;
        AvailableFilter = string.Empty;

        try
        {
            var result = await AdmUserState.GetUserRolesAsync(IdUser);
            if (!result.Success || result.Data is null)
            {
                if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await OnUnauthorized.InvokeAsync();
                    return;
                }

                _assignedRoles = new List<UserRoleAssignmentItemDto>();
                _availableRoles = new List<UserRoleAssignmentItemDto>();
                _initialAssignedIds.Clear();
                ErrorMessage = result.ErrorMessage ?? "No fue posible consultar los roles del usuario.";
                return;
            }

            ApplyRolesPayload(result.Data.Assigned, result.Data.Available);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplyRolesPayload(
        IEnumerable<UserRoleAssignmentItemDto>? assigned,
        IEnumerable<UserRoleAssignmentItemDto>? available)
    {
        _assignedRoles = (assigned ?? Array.Empty<UserRoleAssignmentItemDto>()).ToList();
        _availableRoles = (available ?? Array.Empty<UserRoleAssignmentItemDto>()).ToList();
        _initialAssignedIds.Clear();
        foreach (var item in _assignedRoles)
        {
            _initialAssignedIds.Add(item.IdRole);
        }

        _selectedAssignedIds.Clear();
        _selectedAvailableIds.Clear();
    }

    protected bool IsAssignedSelected(int idRole) => _selectedAssignedIds.Contains(idRole);

    protected bool IsAvailableSelected(int idRole) => _selectedAvailableIds.Contains(idRole);

    protected void HandleAssignedFilterInput(ChangeEventArgs e)
    {
        AssignedFilter = e.Value?.ToString() ?? string.Empty;
    }

    protected void HandleAvailableFilterInput(ChangeEventArgs e)
    {
        AvailableFilter = e.Value?.ToString() ?? string.Empty;
    }

    protected void ToggleAssignedSelection(int idRole, ChangeEventArgs e)
    {
        if (!CanModify || IsSaving)
        {
            return;
        }

        var isChecked = e.Value is bool b && b;
        if (isChecked)
        {
            _selectedAssignedIds.Add(idRole);
        }
        else
        {
            _selectedAssignedIds.Remove(idRole);
        }
    }

    protected void ToggleAvailableSelection(int idRole, ChangeEventArgs e)
    {
        if (!CanModify || IsSaving)
        {
            return;
        }

        var isChecked = e.Value is bool b && b;
        if (isChecked)
        {
            _selectedAvailableIds.Add(idRole);
        }
        else
        {
            _selectedAvailableIds.Remove(idRole);
        }
    }

    protected void HandleAssociateSelected()
    {
        if (!CanAssociateSelected)
        {
            return;
        }

        ErrorMessage = null;
        var toMove = _availableRoles
            .Where(r => _selectedAvailableIds.Contains(r.IdRole))
            .ToList();

        if (toMove.Count == 0)
        {
            return;
        }

        _availableRoles.RemoveAll(r => _selectedAvailableIds.Contains(r.IdRole));
        foreach (var item in toMove)
        {
            if (_assignedRoles.All(r => r.IdRole != item.IdRole))
            {
                _assignedRoles.Add(item);
            }
        }

        _selectedAvailableIds.Clear();
    }

    protected void HandleDisassociateSelected()
    {
        if (!CanDisassociateSelected)
        {
            return;
        }

        ErrorMessage = null;
        var toMove = _assignedRoles
            .Where(r => _selectedAssignedIds.Contains(r.IdRole))
            .ToList();

        if (toMove.Count == 0)
        {
            return;
        }

        _assignedRoles.RemoveAll(r => _selectedAssignedIds.Contains(r.IdRole));
        foreach (var item in toMove)
        {
            if (_availableRoles.All(r => r.IdRole != item.IdRole))
            {
                _availableRoles.Add(item);
            }
        }

        _selectedAssignedIds.Clear();
    }

    protected async Task HandleAcceptChangesAsync()
    {
        if (!CanAcceptChanges)
        {
            return;
        }

        if (IsCreateDraftMode)
        {
            var selectedIds = _assignedRoles
                .Select(r => r.IdRole)
                .Distinct()
                .OrderBy(id => id)
                .ToList();

            await OnDraftSelectionConfirmed.InvokeAsync(selectedIds);
            return;
        }

        IsSaving = true;
        ErrorMessage = null;

        try
        {
            var request = new SyncUserRolesRequestDto
            {
                AssociateRoleIds = PendingAssociateIds,
                DisassociateRoleIds = PendingDisassociateIds
            };

            var result = await AdmUserState.SyncUserRolesAsync(IdUser, request);
            if (!result.Success || result.Data is null)
            {
                if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await OnUnauthorized.InvokeAsync();
                    return;
                }

                ErrorMessage = result.ErrorMessage ?? "No fue posible actualizar los roles del usuario.";
                return;
            }

            ApplyRolesPayload(result.Data.Assigned, result.Data.Available);
            await OnSaved.InvokeAsync("Los roles del usuario se actualizaron exitosamente.");
        }
        finally
        {
            IsSaving = false;
        }
    }

    protected async Task HandleCloseAsync()
    {
        if (IsSaving)
        {
            return;
        }

        await OnClose.InvokeAsync();
    }

    protected async Task HandleKeyDownAsync(KeyboardEventArgs e)
    {
        if (string.Equals(e.Key, "Escape", StringComparison.OrdinalIgnoreCase))
        {
            await HandleCloseAsync();
        }
    }

    private static IReadOnlyList<UserRoleAssignmentItemDto> FilterAndOrder(
        IEnumerable<UserRoleAssignmentItemDto> items,
        string filter)
    {
        var query = items;
        if (!string.IsNullOrWhiteSpace(filter))
        {
            var term = filter.Trim();
            query = query.Where(r =>
                r.Codename.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                r.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(r.Description) && r.Description.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        return query
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Codename, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
