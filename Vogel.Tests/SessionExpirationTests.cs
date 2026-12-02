using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Models;

namespace Vogel.Tests;

/// <summary>
/// Pruebas unitarias para el manejo de sesión caducada en Vogel.Client (Issue #15 / CA-08):
/// interceptor HTTP 401 y validación fail-closed de SessionValidationService.
/// </summary>
public class SessionExpirationTests
{
    [Fact]
    public async Task SessionExpirationHttpHandler_On401ProtectedEndpoint_ShouldClearSessionAndRedirectToLogin()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User { Username = "admin_user", IsSystemAdmin = true });

        var storage = new InMemorySecureSessionStorage();
        await storage.SetItemEncryptedAsync("vogel_backend_token", "expired-token");
        await storage.SetItemEncryptedAsync("vogel_user_session", "{\"username\":\"admin_user\"}");
        await storage.SetItemEncryptedAsync("vogel_server_session_marker", "marker-1");

        var nav = new TestNavigationManager("https://localhost/admsec/role");

        var handler = new SessionExpirationHttpHandler(sessionState, storage, nav)
        {
            InnerHandler = new StaticStatusHandler(HttpStatusCode.Unauthorized)
        };

        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
        var response = await client.GetAsync("api/roles");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(sessionState.IsAuthenticated);
        Assert.Null(await storage.GetItemDecryptedAsync("vogel_backend_token"));
        Assert.Null(await storage.GetItemDecryptedAsync("vogel_user_session"));
        Assert.Null(await storage.GetItemDecryptedAsync("vogel_server_session_marker"));
        Assert.Equal("/login?reason=expired", nav.LastNavigatedUri);
    }

    [Fact]
    public async Task SessionExpirationHttpHandler_On401LoginEndpoint_ShouldNotRedirectOrClearSession()
    {
        var sessionState = new SessionState();
        var storage = new InMemorySecureSessionStorage();
        var nav = new TestNavigationManager("https://localhost/login");

        var handler = new SessionExpirationHttpHandler(sessionState, storage, nav)
        {
            InnerHandler = new StaticStatusHandler(HttpStatusCode.Unauthorized)
        };

        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
        var response = await client.PostAsync("api/auth/login", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(nav.LastNavigatedUri);
    }

    [Fact]
    public async Task SessionValidationService_WhenAuthenticatedWithoutToken_ShouldFailClosedAndClearSession()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User { Username = "admin_user", IsSystemAdmin = true });

        var storage = new InMemorySecureSessionStorage();
        await storage.SetItemEncryptedAsync("vogel_server_session_marker", "marker-1");
        // Token intencionalmente ausente

        var callCounter = new CountingValidationHandler();
        using var client = new HttpClient(callCounter) { BaseAddress = new Uri("https://localhost/") };
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SessionValidation:TtlSeconds"] = "10" })
            .Build();

        using var service = new SessionValidationService(client, storage, new NoOpClientLogger(), config, sessionState);

        var isValid = await service.EnsureValidAsync();

        Assert.False(isValid);
        Assert.False(sessionState.IsAuthenticated);
        Assert.Equal(0, callCounter.CallCount);
    }

    [Fact]
    public async Task SessionValidationService_WhenSessionClearedExternally_ShouldInvalidateTtlCacheImmediately()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User { Username = "admin_user", IsSystemAdmin = true });

        var storage = new InMemorySecureSessionStorage();
        await storage.SetItemEncryptedAsync("vogel_backend_token", "valid-token");
        await storage.SetItemEncryptedAsync("vogel_server_session_marker", "638000000000000000:inst-1");

        var callCounter = new CountingValidationHandler();
        using var client = new HttpClient(callCounter) { BaseAddress = new Uri("https://localhost/") };
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SessionValidation:TtlSeconds"] = "60" })
            .Build();

        using var service = new SessionValidationService(client, storage, new NoOpClientLogger(), config, sessionState);

        // Primera validación exitosa llena la caché TTL de 60s y captura InactivityTimeoutMinutes del servidor
        Assert.True(await service.EnsureValidAsync());
        Assert.Equal(5, service.ServerInactivityTimeoutMinutes);
        Assert.Equal(1, callCounter.CallCount);

        // Segunda validación usa caché TTL
        Assert.True(await service.EnsureValidAsync());
        Assert.Equal(1, callCounter.CallCount);

        // Al invalidar la sesión externamente (p.ej. interceptor 401), la caché TTL debe limpiarse de inmediato
        sessionState.ClearUser();
        callCounter.ReturnValid = false;

        Assert.False(await service.EnsureValidAsync());
        Assert.Equal(2, callCounter.CallCount);
    }

    private sealed class StaticStatusHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;
        public StaticStatusHandler(HttpStatusCode statusCode) => _statusCode = statusCode;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(_statusCode));
    }

    private sealed class CountingValidationHandler : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public bool ReturnValid { get; set; } = true;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            var dto = new SessionValidationDto
            {
                ServerStartUtc = new DateTime(638000000000000000, DateTimeKind.Utc),
                InstanceId = "inst-1",
                Valid = ReturnValid,
                TtlSeconds = 60,
                InactivityTimeoutMinutes = 5
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(dto)
            });
        }
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public string? LastNavigatedUri { get; private set; }

        public TestNavigationManager(string initialUri)
        {
            Initialize("https://localhost/", initialUri);
        }

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
            LastNavigatedUri = uri;
            Uri = ToAbsoluteUri(uri).ToString();
        }

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            LastNavigatedUri = uri;
            Uri = ToAbsoluteUri(uri).ToString();
        }
    }

    private sealed class InMemorySecureSessionStorage : ISecureSessionStorageService
    {
        private readonly Dictionary<string, string> _store = new(StringComparer.Ordinal);

        public ValueTask SetItemEncryptedAsync(string key, string plainValue)
        {
            _store[key] = plainValue;
            return ValueTask.CompletedTask;
        }

        public ValueTask<string?> GetItemDecryptedAsync(string key) =>
            ValueTask.FromResult(_store.TryGetValue(key, out var val) ? val : null);

        public ValueTask SetItemEncryptedObjectAsync<T>(string key, T value)
        {
            _store[key] = System.Text.Json.JsonSerializer.Serialize(value);
            return ValueTask.CompletedTask;
        }

        public ValueTask<T?> GetItemDecryptedObjectAsync<T>(string key)
        {
            if (!_store.TryGetValue(key, out var raw))
            {
                return ValueTask.FromResult<T?>(default);
            }
            return ValueTask.FromResult(System.Text.Json.JsonSerializer.Deserialize<T>(raw));
        }

        public ValueTask RemoveItemAsync(string key)
        {
            _store.Remove(key);
            return ValueTask.CompletedTask;
        }

        public ValueTask ClearAsync()
        {
            _store.Clear();
            return ValueTask.CompletedTask;
        }

        public ValueTask SetActiveIdParentAsync(int idParent) => ValueTask.CompletedTask;
        public ValueTask<int> GetActiveIdParentAsync() => ValueTask.FromResult(0);
    }

    private sealed class NoOpClientLogger : IClientLogger
    {
        public Task LogInformationAsync(string message, string? source = null) => Task.CompletedTask;
        public Task LogWarningAsync(string message, string? source = null) => Task.CompletedTask;
        public Task LogErrorAsync(string message, Exception? exception = null, string? source = null) => Task.CompletedTask;
    }
}
