using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmUser;

/// <summary>
/// Code-behind del diálogo flotante "Ver Sistemas" para administrar las asociaciones
/// multi-sistema de un usuario. Los cambios solo se persisten al pulsar "Aceptar cambios".
/// </summary>
public partial class AdmUserSystemsModal : ComponentBase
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
    public IReadOnlyCollection<int>? PreselectedSystemIds { get; set; }

    [Parameter]
    public EventCallback<IReadOnlyCollection<int>> OnDraftSelectionConfirmed { get; set; }

    [Parameter]
    public EventCallback OnClose { get; set; }

    [Parameter]
    public EventCallback OnUnauthorized { get; set; }

    [Parameter]
    public EventCallback<string> OnSaved { get; set; }

    private readonly HashSet<int> _initialAssociatedIds = new();
    private readonly HashSet<int> _selectedAssociatedIds = new();
    private readonly HashSet<int> _selectedAvailableIds = new();

    private List<UserSystemAssignmentItemDto> _associatedSystems = new();
    private List<UserSystemAssignmentItemDto> _availableSystems = new();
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
    protected string AssociatedFilter { get; private set; } = string.Empty;
    protected string AvailableFilter { get; private set; } = string.Empty;

    protected int AssociatedSystemsCount => _associatedSystems.Count;
    protected int AvailableSystemsCount => _availableSystems.Count;

    protected IReadOnlyList<UserSystemAssignmentItemDto> FilteredAssociatedSystems =>
        FilterAndOrder(_associatedSystems, AssociatedFilter);

    protected IReadOnlyList<UserSystemAssignmentItemDto> FilteredAvailableSystems =>
        FilterAndOrder(_availableSystems, AvailableFilter);

    private List<int> PendingAssociateIds =>
        _associatedSystems
            .Select(s => s.IdSystem)
            .Where(id => !_initialAssociatedIds.Contains(id))
            .Distinct()
            .ToList();

    private List<int> PendingDisassociateIds =>
        _initialAssociatedIds
            .Where(id => _associatedSystems.All(s => s.IdSystem != id))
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
                parts.Add($"+{toAdd} a asociar");
            }
            if (toRemove > 0)
            {
                parts.Add($"-{toRemove} a desasociar");
            }

            return string.Join(" / ", parts);
        }
    }

    protected bool CanAssociateSelected =>
        CanModify && !IsLoading && !IsSaving && _selectedAvailableIds.Count > 0;

    protected bool CanDisassociateSelected =>
        CanModify && !IsLoading && !IsSaving && _selectedAssociatedIds.Count > 0;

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
            await LoadActiveSystemsForDraftAsync();
        }
        else
        {
            await LoadSystemsAsync();
        }
    }

    private async Task LoadActiveSystemsForDraftAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        _selectedAssociatedIds.Clear();
        _selectedAvailableIds.Clear();
        AssociatedFilter = string.Empty;
        AvailableFilter = string.Empty;

        try
        {
            var result = await AdmUserState.GetActiveSystemsForNewUserAsync();
            if (!result.Success || result.Data is null)
            {
                if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await OnUnauthorized.InvokeAsync();
                    return;
                }

                _associatedSystems = new List<UserSystemAssignmentItemDto>();
                _availableSystems = new List<UserSystemAssignmentItemDto>();
                _initialAssociatedIds.Clear();
                ErrorMessage = result.ErrorMessage ?? "No fue posible consultar los sistemas activos disponibles.";
                return;
            }

            var preselected = PreselectedSystemIds is not null
                ? new HashSet<int>(PreselectedSystemIds.Where(id => id > 0))
                : new HashSet<int>();

            var associated = result.Data.Where(s => preselected.Contains(s.IdSystem)).ToList();
            var available = result.Data.Where(s => !preselected.Contains(s.IdSystem)).ToList();
            ApplySystemsPayload(associated, available);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadSystemsAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        _selectedAssociatedIds.Clear();
        _selectedAvailableIds.Clear();
        AssociatedFilter = string.Empty;
        AvailableFilter = string.Empty;

        try
        {
            var result = await AdmUserState.GetUserSystemsAsync(IdUser);
            if (!result.Success || result.Data is null)
            {
                if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await OnUnauthorized.InvokeAsync();
                    return;
                }

                _associatedSystems = new List<UserSystemAssignmentItemDto>();
                _availableSystems = new List<UserSystemAssignmentItemDto>();
                _initialAssociatedIds.Clear();
                ErrorMessage = result.ErrorMessage ?? "No fue posible consultar los sistemas del usuario.";
                return;
            }

            ApplySystemsPayload(result.Data.Associated, result.Data.Available);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplySystemsPayload(
        IEnumerable<UserSystemAssignmentItemDto>? associated,
        IEnumerable<UserSystemAssignmentItemDto>? available)
    {
        _associatedSystems = (associated ?? Array.Empty<UserSystemAssignmentItemDto>()).ToList();
        _availableSystems = (available ?? Array.Empty<UserSystemAssignmentItemDto>()).ToList();
        _initialAssociatedIds.Clear();
        foreach (var item in _associatedSystems)
        {
            _initialAssociatedIds.Add(item.IdSystem);
        }

        _selectedAssociatedIds.Clear();
        _selectedAvailableIds.Clear();
    }

    protected bool IsAssociatedSelected(int idSystem) => _selectedAssociatedIds.Contains(idSystem);

    protected bool IsAvailableSelected(int idSystem) => _selectedAvailableIds.Contains(idSystem);

    protected void HandleAssociatedFilterInput(ChangeEventArgs e)
    {
        AssociatedFilter = e.Value?.ToString() ?? string.Empty;
    }

    protected void HandleAvailableFilterInput(ChangeEventArgs e)
    {
        AvailableFilter = e.Value?.ToString() ?? string.Empty;
    }

    protected void ToggleAssociatedSelection(int idSystem, ChangeEventArgs e)
    {
        if (!CanModify || IsSaving)
        {
            return;
        }

        var isChecked = e.Value is bool b && b;
        if (isChecked)
        {
            _selectedAssociatedIds.Add(idSystem);
        }
        else
        {
            _selectedAssociatedIds.Remove(idSystem);
        }
    }

    protected void ToggleAvailableSelection(int idSystem, ChangeEventArgs e)
    {
        if (!CanModify || IsSaving)
        {
            return;
        }

        var isChecked = e.Value is bool b && b;
        if (isChecked)
        {
            _selectedAvailableIds.Add(idSystem);
        }
        else
        {
            _selectedAvailableIds.Remove(idSystem);
        }
    }

    protected void HandleAssociateSelected()
    {
        if (!CanAssociateSelected)
        {
            return;
        }

        ErrorMessage = null;
        var toMove = _availableSystems
            .Where(s => _selectedAvailableIds.Contains(s.IdSystem))
            .ToList();

        if (toMove.Count == 0)
        {
            return;
        }

        foreach (var item in toMove)
        {
            _availableSystems.Remove(item);
            if (_associatedSystems.All(s => s.IdSystem != item.IdSystem))
            {
                _associatedSystems.Add(item);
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
        var toMove = _associatedSystems
            .Where(s => _selectedAssociatedIds.Contains(s.IdSystem))
            .ToList();

        if (toMove.Count == 0)
        {
            return;
        }

        foreach (var item in toMove)
        {
            _associatedSystems.Remove(item);
            if (_availableSystems.All(s => s.IdSystem != item.IdSystem))
            {
                _availableSystems.Add(item);
            }
        }

        _selectedAssociatedIds.Clear();
    }

    protected async Task HandleAcceptChangesAsync()
    {
        if (!CanAcceptChanges)
        {
            return;
        }

        if (IsCreateDraftMode)
        {
            var finalIds = _associatedSystems
                .Select(s => s.IdSystem)
                .Where(id => id > 0)
                .Distinct()
                .OrderBy(id => id)
                .ToList();

            await OnDraftSelectionConfirmed.InvokeAsync(finalIds);
            await OnClose.InvokeAsync();
            return;
        }

        ErrorMessage = null;
        IsSaving = true;

        try
        {
            var request = new SyncUserSystemsRequestDto
            {
                AssociateSystemIds = PendingAssociateIds,
                DisassociateSystemIds = PendingDisassociateIds
            };

            var result = await AdmUserState.SyncUserSystemsAsync(IdUser, request);
            if (!result.Success || result.Data is null)
            {
                if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await OnUnauthorized.InvokeAsync();
                    return;
                }

                ErrorMessage = result.ErrorMessage ?? "No fue posible guardar las asociaciones de sistemas del usuario.";
                return;
            }

            ApplySystemsPayload(result.Data.Associated, result.Data.Available);
            await OnSaved.InvokeAsync("Las asociaciones de sistemas del usuario se actualizaron exitosamente.");
            await OnClose.InvokeAsync();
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
        if (string.Equals(e.Key, "Escape", StringComparison.OrdinalIgnoreCase) && !IsSaving)
        {
            await OnClose.InvokeAsync();
        }
    }

    private static IReadOnlyList<UserSystemAssignmentItemDto> FilterAndOrder(
        List<UserSystemAssignmentItemDto> source,
        string filter)
    {
        IEnumerable<UserSystemAssignmentItemDto> query = source;
        if (!string.IsNullOrWhiteSpace(filter))
        {
            var term = filter.Trim();
            query = query.Where(s =>
                (!string.IsNullOrEmpty(s.Alias) && s.Alias.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(s.Name) && s.Name.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        return query
            .OrderBy(s => s.Alias, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
