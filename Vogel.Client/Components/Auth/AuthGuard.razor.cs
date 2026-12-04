using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Client.Pages;

namespace Vogel.Client.Components;

/// <summary>
/// Code-behind para AuthGuard. Controla el acceso a páginas según el estado de autenticación
/// y valida la vigencia de la sesión al ingresar a opciones controladas por privilegios.
/// </summary>
public class AuthGuardBase : ComponentBase, IDisposable
{
    [Inject] protected SessionState SessionState { get; set; } = default!;
    [Inject] protected NavigationManager NavigationManager { get; set; } = default!;
    [Inject] protected ISessionValidationService SessionValidationService { get; set; } = default!;
    [Inject] protected ISecureSessionStorageService SessionStorage { get; set; } = default!;

    /// <summary>
    /// Ruta activa que se va a renderizar.
    /// </summary>
    [Parameter]
    public RouteData RouteData { get; set; } = default!;

    /// <summary>
    /// Contenido a renderizar cuando el usuario está autenticado.
    /// </summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; } = default!;

    // Páginas públicas que no requieren autenticación
    private static readonly HashSet<Type> _publicPages = new()
    {
        typeof(LoginView)
    };

    /// <summary>
    /// Indica que la validación/verificación terminó y el contenido puede mostrarse.
    /// Evita desplegar brevemente una vista protegida antes de redirigir al login.
    /// </summary>
    protected bool _ready;

    /// <summary>
    /// Indica si la ruta actual es pública (por ejemplo /login).
    /// </summary>
    protected bool _isPublicPage;

    private bool _checking;
    private bool _recheckRequested;

    protected override void OnInitialized()
    {
        SessionState.OnChange += HandleSessionStateChanged;
    }

    protected override async Task OnParametersSetAsync()
    {
        if (_checking)
        {
            _recheckRequested = true;
            return;
        }

        _checking = true;

        try
        {
            do
            {
                _recheckRequested = false;
                _isPublicPage = _publicPages.Contains(RouteData.PageType);

                if (_isPublicPage)
                {
                    if (SessionState.IsAuthenticated)
                    {
                        var destination = SessionState.IsPendingPasswordChange ? "/change-password" : "/";
                        _ready = false;
                        NavigationManager.NavigateTo(destination, replace: true);
                        return;
                    }

                    _ready = true;
                    continue;
                }

                if (!SessionState.IsAuthenticated)
                {
                    _ready = false;
                    NavigationManager.NavigateTo("/login", replace: true);
                    return;
                }

                // En estado restringido (locked = 'P'), bloquear toda ruta distinta a ChangePasswordView
                // y validar únicamente presencia de token sin exigir EnsureValidAsync() contra /auth.
                if (SessionState.IsPendingPasswordChange)
                {
                    if (RouteData.PageType != typeof(ChangePasswordView))
                    {
                        _ready = false;
                        NavigationManager.NavigateTo("/change-password", replace: true);
                        return;
                    }

                    var token = await SessionStorage.GetItemDecryptedAsync(AuthenticationService.BackendTokenKey);
                    if (string.IsNullOrWhiteSpace(token))
                    {
                        await SessionValidationService.InvalidateSessionAsync();
                        _ready = false;
                        NavigationManager.NavigateTo("/login?reason=expired", replace: true);
                        return;
                    }

                    _ready = true;
                    continue;
                }

                // Validar vigencia de la sesión antes de desplegar cualquier opción protegida.
                var sessionValid = await SessionValidationService.EnsureValidAsync();
                if (!sessionValid || !SessionState.IsAuthenticated)
                {
                    await SessionValidationService.InvalidateSessionAsync();
                    _ready = false;
                    NavigationManager.NavigateTo("/login?reason=expired", replace: true);
                    return;
                }

                _ready = true;
            }
            while (_recheckRequested);
        }
        finally
        {
            _checking = false;
        }
    }

    private void HandleSessionStateChanged()
    {
        if (!_isPublicPage && !SessionState.IsAuthenticated)
        {
            _ready = false;
            _ = InvokeAsync(() =>
            {
                StateHasChanged();
                var relativePath = NavigationManager.ToBaseRelativePath(NavigationManager.Uri);
                if (!relativePath.StartsWith("login", StringComparison.OrdinalIgnoreCase))
                {
                    NavigationManager.NavigateTo("/login", replace: true);
                }
            });
        }
    }

    public void Dispose()
    {
        SessionState.OnChange -= HandleSessionStateChanged;
        GC.SuppressFinalize(this);
    }
}
