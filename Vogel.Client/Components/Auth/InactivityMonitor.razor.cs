using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Vogel.Client.Services;

namespace Vogel.Client.Components;

/// <summary>
/// Componente Code-Behind que monitorea la actividad del usuario en el navegador
/// y gestiona el cierre de sesión automático por inactividad basado en reloj real (UTC),
/// invalidando por completo SessionState, almacenamiento seguro, caché TTL y token en el BFF.
/// Corresponde a la sección 5.1 del Requerimiento Maestro e Issue #15.
/// </summary>
public partial class InactivityMonitor : ComponentBase, IAsyncDisposable
{
    private const double PollIntervalMs = 5_000;

    [Inject] private IJSRuntime JSRuntime { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    [Inject] private IClientLogger Logger { get; set; } = default!;
    [Inject] private IAuthenticationService AuthService { get; set; } = default!;
    [Inject] private ISessionValidationService SessionValidationService { get; set; } = default!;
    [Inject] private SessionState SessionState { get; set; } = default!;

    /// <summary>
    /// Tiempo máximo en minutos de inactividad antes de forzar el cierre de sesión.
    /// Configurable desde Vogel.Server/appsettings.json (por defecto 15 minutos).
    /// </summary>
    [Parameter] public int TimeoutMinutes { get; set; } = 15;

    /// <summary>
    /// Evento opcional invocado al producirse el vencimiento por inactividad.
    /// </summary>
    [Parameter] public EventCallback OnTimeout { get; set; }

    private DotNetObjectReference<InactivityMonitor>? _dotNetRef;
    private System.Timers.Timer? _checkTimer;
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private bool _timeoutTriggered;
    private bool _disposed;

    private TimeSpan EffectiveTimeout => TimeSpan.FromMinutes(Math.Max(TimeoutMinutes, 1));

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            _lastActivityUtc = DateTime.UtcNow;
            _timeoutTriggered = false;
            _dotNetRef = DotNetObjectReference.Create(this);
            await JSRuntime.InvokeVoidAsync("vogelInactivity.init", _dotNetRef);
            StartCheckTimer();
        }
    }

    /// <summary>
    /// Método invocado desde JavaScript cuando se detecta actividad del usuario (teclado, mouse, touch).
    /// Si el tiempo real de inactividad ya se cumplió (p. ej. pestaña suspendida en segundo plano),
    /// dispara el cierre inmediato en lugar de extender una sesión vencida.
    /// </summary>
    [JSInvokable]
    public async Task OnUserActivity()
    {
        if (_disposed || _timeoutTriggered || !SessionState.IsAuthenticated)
        {
            return;
        }

        if (DateTime.UtcNow - _lastActivityUtc >= EffectiveTimeout)
        {
            await HandleInactivityTimeoutAsync();
            return;
        }

        _lastActivityUtc = DateTime.UtcNow;
    }

    private void StartCheckTimer()
    {
        StopAndDisposeTimer();

        _checkTimer = new System.Timers.Timer(PollIntervalMs)
        {
            AutoReset = true
        };
        _checkTimer.Elapsed += async (_, _) => await CheckInactivityAsync();
        _checkTimer.Start();
    }

    private async Task CheckInactivityAsync()
    {
        if (_disposed || _timeoutTriggered || !SessionState.IsAuthenticated)
        {
            return;
        }

        if (DateTime.UtcNow - _lastActivityUtc >= EffectiveTimeout)
        {
            await HandleInactivityTimeoutAsync();
        }
    }

    private async Task HandleInactivityTimeoutAsync()
    {
        if (_timeoutTriggered || _disposed)
        {
            return;
        }

        _timeoutTriggered = true;
        StopAndDisposeTimer();

        await InvokeAsync(async () =>
        {
            try
            {
                await Logger.LogWarningAsync(
                    $"Sesión cerrada automáticamente tras {Math.Max(TimeoutMinutes, 1)} minutos de inactividad.",
                    nameof(InactivityMonitor));
            }
            catch
            {
                // No bloquear el cierre de sesión si falla el registro remoto
            }

            try
            {
                await AuthService.LogoutAsync();
            }
            catch
            {
                // Garantizado igualmente por InvalidateSessionAsync()
            }

            try
            {
                await SessionValidationService.InvalidateSessionAsync();
            }
            catch
            {
                SessionState.ClearUser();
            }

            if (OnTimeout.HasDelegate)
            {
                try
                {
                    await OnTimeout.InvokeAsync();
                }
                catch
                {
                    // Ignorar errores del callback opcional
                }
            }

            Navigation.NavigateTo("/login?reason=expired", replace: true);
        });
    }

    private void StopAndDisposeTimer()
    {
        if (_checkTimer != null)
        {
            _checkTimer.Stop();
            _checkTimer.Dispose();
            _checkTimer = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        StopAndDisposeTimer();

        if (_dotNetRef != null)
        {
            try
            {
                await JSRuntime.InvokeVoidAsync("vogelInactivity.dispose");
            }
            catch
            {
                // Ignorar si el runtime de JS ya fue desmontado al cerrar la página
            }
            _dotNetRef.Dispose();
            _dotNetRef = null;
        }
    }
}
