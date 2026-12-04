using System.Net;
using Microsoft.AspNetCore.Components;

namespace Vogel.Client.Services;

/// <summary>
/// DelegatingHandler centralizado para el HttpClient del BFF en Vogel.Client.
/// Intercepta respuestas 401 Unauthorized en endpoints protegidos, invalida de inmediato
/// el estado de sesión y el almacenamiento seguro del navegador, y redirige al usuario a /login?reason=expired.
/// </summary>
public sealed class SessionExpirationHttpHandler : DelegatingHandler
{
    private const string ServerMarkerKey = "vogel_server_session_marker";
    private const string SessionUserKey = "vogel_user_session";
    private const string BackendTokenKey = "vogel_backend_token";

    private readonly SessionState _sessionState;
    private readonly ISecureSessionStorageService _sessionStorage;
    private readonly NavigationManager _navigationManager;

    public SessionExpirationHttpHandler(
        SessionState sessionState,
        ISecureSessionStorageService sessionStorage,
        NavigationManager navigationManager)
    {
        _sessionState = sessionState;
        _sessionStorage = sessionStorage;
        _navigationManager = navigationManager;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized && !IsExcludedEndpoint(request.RequestUri))
        {
            await HandleUnauthorizedAsync();
        }

        return response;
    }

    private async Task HandleUnauthorizedAsync()
    {
        var wasAuthenticated = _sessionState.IsAuthenticated;

        try { await _sessionStorage.RemoveItemAsync(ServerMarkerKey); } catch { }
        try { await _sessionStorage.RemoveItemAsync(SessionUserKey); } catch { }
        try { await _sessionStorage.RemoveItemAsync(BackendTokenKey); } catch { }

        if (wasAuthenticated)
        {
            _sessionState.ClearUser();
        }

        var relativePath = _navigationManager.ToBaseRelativePath(_navigationManager.Uri);
        if (!relativePath.StartsWith("login", StringComparison.OrdinalIgnoreCase))
        {
            _navigationManager.NavigateTo("/login?reason=expired", replace: true);
        }
    }

    private static bool IsExcludedEndpoint(Uri? requestUri)
    {
        if (requestUri is null)
        {
            return false;
        }

        var path = requestUri.IsAbsoluteUri
            ? requestUri.AbsolutePath
            : requestUri.OriginalString.Split('?', '#')[0];

        var normalized = path.Trim().Trim('/');

        return normalized.Equals("api/auth/login", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("api/v1/auth/login", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("api/auth/logout", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("api/v1/auth/logout", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("api/auth/change-password", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("api/v1/auth/change-password", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("api/session/validate", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("api/logs", StringComparison.OrdinalIgnoreCase);
    }
}
