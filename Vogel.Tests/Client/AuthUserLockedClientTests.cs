using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Vogel.Client.Components;
using Vogel.Client.Layout;
using Vogel.Client.Pages;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Tests.Client;

/// <summary>
/// Pruebas unitarias y de renderizado de Vogel.Client para el manejo del estado
/// de bloqueo de usuario (locked = 'N' | 'P' | 'S') cubriendo CA-01 a CA-08 (Fase 4 - T4.3).
/// </summary>
public class AuthUserLockedClientTests
{
    // =========================================================================
    // 1. SessionState.IsPendingPasswordChange
    // =========================================================================

    [Fact]
    public void SessionState_IsPendingPasswordChange_ShouldReflectUserLockedState()
    {
        var sessionState = new SessionState();

        // Sin autenticar -> false
        Assert.False(sessionState.IsAuthenticated);
        Assert.False(sessionState.IsPendingPasswordChange);

        // locked = 'N' -> false
        sessionState.SetUser(new User { Username = "normal_user", Locked = UserLockStatus.None });
        Assert.True(sessionState.IsAuthenticated);
        Assert.False(sessionState.IsPendingPasswordChange);

        // locked = 'P' -> true
        sessionState.SetUser(new User { Username = "pending_user", Locked = UserLockStatus.PendingPasswordChange });
        Assert.True(sessionState.IsAuthenticated);
        Assert.True(sessionState.IsPendingPasswordChange);

        // locked = 'S' -> false
        sessionState.SetUser(new User { Username = "locked_user", Locked = UserLockStatus.Security });
        Assert.False(sessionState.IsPendingPasswordChange);

        // ClearUser -> false
        sessionState.ClearUser();
        Assert.False(sessionState.IsPendingPasswordChange);
    }

    [Theory]
    [InlineData(UserLockStatus.PendingPasswordChange)]
    [InlineData(UserLockStatus.Security)]
    public void SessionState_WhenPendingOrSecurityLocked_GetPrivilegeAndGetPrivilegeByActionShouldReturnNullEvenIfPrivilegesPresent(string lockedStatus)
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User
        {
            Username = "restricted_user",
            Locked = lockedStatus,
            IsSystemAdmin = true,
            IsMicroIdSystemAdmin = true,
            Privileges =
            [
                new Privilege
                {
                    Id = 1,
                    Codename = "adm_user",
                    Action = "/admsec/user",
                    Access = new PrivilegeAccess { Read = true, Create = true, Modify = true, Delete = true }
                }
            ]
        });

        Assert.Null(sessionState.GetPrivilege("adm_user"));
        Assert.Null(sessionState.GetPrivilegeByAction("/admsec/user"));
        Assert.False(sessionState.HasPrivilegeAccess("adm_user", PrivilegeAction.Read));
        Assert.False(sessionState.HasPrivilegeAccessByAction("/admsec/user", PrivilegeAction.Read));
    }

    // =========================================================================
    // 2. SessionValidationService & AuthenticationService (T3.2 / CA-01 / CA-02)
    // =========================================================================

    [Fact]
    public async Task SessionValidationService_EstablishSessionWithSkipToken_ShouldNotAttachBearerHeader()
    {
        var sessionState = new SessionState();
        var storage = new InMemorySecureSessionStorage();
        await storage.SetItemEncryptedAsync(AuthenticationService.BackendTokenKey, "restricted-jwt-token");

        HttpRequestMessage? capturedRequest = null;
        var handler = new DelegateHttpMessageHandler(req =>
        {
            capturedRequest = req;
            var dto = new SessionValidationDto
            {
                ServerStartUtc = new DateTime(638000000000000000, DateTimeKind.Utc),
                InstanceId = "inst-pending",
                Valid = true,
                TtlSeconds = 10,
                InactivityTimeoutMinutes = 15
            };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(dto)
            };
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
        var config = new ConfigurationBuilder().Build();
        using var service = new SessionValidationService(client, storage, new NoOpClientLogger(), config, sessionState);

        var ok = await service.EstablishSessionAsync(skipTokenValidation: true);

        Assert.True(ok);
        Assert.NotNull(capturedRequest);
        Assert.Null(capturedRequest!.Headers.Authorization);
        Assert.NotNull(await storage.GetItemDecryptedAsync("vogel_server_session_marker"));
    }

    [Fact]
    public async Task SessionValidationService_EstablishSessionWithSkipToken_ShouldNotPopulatePositiveTtlCache()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User { Username = "pending_user", Locked = UserLockStatus.PendingPasswordChange });

        var storage = new InMemorySecureSessionStorage();
        await storage.SetItemEncryptedAsync(AuthenticationService.BackendTokenKey, "restricted-jwt-token");

        var callCount = 0;
        var handler = new DelegateHttpMessageHandler(req =>
        {
            callCount++;
            var hasBearer = req.Headers.Authorization?.Scheme == "Bearer";
            var dto = new SessionValidationDto
            {
                ServerStartUtc = new DateTime(638000000000000000, DateTimeKind.Utc),
                InstanceId = "inst-pending",
                Valid = !hasBearer,
                TtlSeconds = 60,
                InactivityTimeoutMinutes = 15
            };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(dto)
            };
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SessionValidation:TtlSeconds"] = "60" })
            .Build();
        using var service = new SessionValidationService(client, storage, new NoOpClientLogger(), config, sessionState);

        // 1. Establecer marcador omitiendo token (no debe poblar caché positiva de TTL)
        Assert.True(await service.EstablishSessionAsync(skipTokenValidation: true));
        Assert.Equal(1, callCount);

        // 2. Cualquier llamada posterior a EnsureValidAsync() debe consultar al BFF (no usar caché)
        var valid = await service.EnsureValidAsync();
        Assert.False(valid);
        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task AuthenticationService_LogoutAsync_ShouldSendBearerTokenBeforeClearingStorage()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User { Username = "pending_user", Locked = UserLockStatus.PendingPasswordChange });

        var storage = new InMemorySecureSessionStorage();
        await storage.SetItemEncryptedAsync(AuthenticationService.BackendTokenKey, "jwt-to-revoke-123");
        await storage.SetItemEncryptedAsync(AuthenticationService.SessionUserKey, "{\"username\":\"pending_user\"}");

        HttpRequestMessage? capturedLogoutRequest = null;
        string? tokenInStorageDuringRequest = null;

        var handler = new DelegateHttpMessageHandler(req =>
        {
            capturedLogoutRequest = req;
            tokenInStorageDuringRequest = storage.GetItemDecryptedAsync(AuthenticationService.BackendTokenKey).AsTask().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
        var authService = new AuthenticationService(
            client, sessionState, storage, new FakeSessionValidationService(), new NoOpClientLogger(), new ConfigurationBuilder().Build());

        await authService.LogoutAsync();

        Assert.NotNull(capturedLogoutRequest);
        Assert.Equal(HttpMethod.Post, capturedLogoutRequest!.Method);
        Assert.EndsWith("api/auth/logout", capturedLogoutRequest.RequestUri?.ToString());
        Assert.Equal("Bearer", capturedLogoutRequest.Headers.Authorization?.Scheme);
        Assert.Equal("jwt-to-revoke-123", capturedLogoutRequest.Headers.Authorization?.Parameter);
        Assert.Equal("jwt-to-revoke-123", tokenInStorageDuringRequest);

        // Tras logout, el estado y el almacenamiento deben quedar limpios
        Assert.False(sessionState.IsAuthenticated);
        Assert.Null(await storage.GetItemDecryptedAsync(AuthenticationService.BackendTokenKey));
        Assert.Null(await storage.GetItemDecryptedAsync(AuthenticationService.SessionUserKey));
    }

    [Fact]
    public async Task AuthenticationService_LoginAsync_WithPendingUser_ShouldSkipTokenValidationAndPersistLockedP()
    {
        var sessionState = new SessionState();
        var storage = new InMemorySecureSessionStorage();
        var validation = new FakeSessionValidationService();

        var handler = new DelegateHttpMessageHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new LoginResponseDto
                {
                    Success = true,
                    User = new User
                    {
                        Username = "pending_pw_user",
                        Locked = UserLockStatus.PendingPasswordChange,
                        AllowPasswordChange = true,
                        Privileges = []
                    }
                })
            };
            resp.Headers.Add("X-Session-Token", "jwt-pending-123");
            return resp;
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
        var authService = new AuthenticationService(
            client, sessionState, storage, validation, new NoOpClientLogger(), new ConfigurationBuilder().Build());

        var (success, error) = await authService.LoginAsync("pending_pw_user", "Temp1234!");

        Assert.True(success);
        Assert.Equal(string.Empty, error);
        Assert.True(sessionState.IsAuthenticated);
        Assert.True(sessionState.IsPendingPasswordChange);
        Assert.Equal(UserLockStatus.PendingPasswordChange, sessionState.CurrentUser?.Locked);
        Assert.Equal("jwt-pending-123", await storage.GetItemDecryptedAsync(AuthenticationService.BackendTokenKey));
        Assert.True(validation.EstablishSkipTokenCalled);
        Assert.False(validation.EstablishDefaultCalled);
    }

    [Fact]
    public async Task AuthenticationService_LoginAsync_WithSecurityLocked403_ShouldReturnLockMessageWithoutSession()
    {
        var sessionState = new SessionState();
        var storage = new InMemorySecureSessionStorage();
        var validation = new FakeSessionValidationService();

        const string expectedMsg = "El usuario se encuentra bloqueado por seguridad. Contacte al administrador del sistema.";
        var handler = new DelegateHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = JsonContent.Create(new LoginResponseDto
            {
                Success = false,
                Message = expectedMsg
            })
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
        var authService = new AuthenticationService(
            client, sessionState, storage, validation, new NoOpClientLogger(), new ConfigurationBuilder().Build());

        var (success, error) = await authService.LoginAsync("locked_user", "Pass1234!");

        Assert.False(success);
        Assert.Equal(expectedMsg, error);
        Assert.False(sessionState.IsAuthenticated);
        Assert.Null(await storage.GetItemDecryptedAsync(AuthenticationService.BackendTokenKey));
    }

    // =========================================================================
    // 3. SessionExpirationHttpHandler (T3.3 / CA-04)
    // =========================================================================

    [Theory]
    [InlineData("api/auth/change-password")]
    [InlineData("api/v1/auth/change-password")]
    public async Task SessionExpirationHttpHandler_On401ChangePassword_ShouldNotClearSessionOrRedirect(string endpoint)
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User { Username = "pending_user", Locked = UserLockStatus.PendingPasswordChange });

        var storage = new InMemorySecureSessionStorage();
        await storage.SetItemEncryptedAsync(AuthenticationService.BackendTokenKey, "valid-pending-token");
        await storage.SetItemEncryptedAsync(AuthenticationService.SessionUserKey, "{\"username\":\"pending_user\"}");
        await storage.SetItemEncryptedAsync("vogel_server_session_marker", "marker-1");

        var nav = new TestNavigationManager("https://localhost/change-password");

        var handler = new SessionExpirationHttpHandler(sessionState, storage, nav)
        {
            InnerHandler = new DelegateHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized))
        };

        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
        var response = await client.PostAsync(endpoint, null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(sessionState.IsAuthenticated);
        Assert.Equal("valid-pending-token", await storage.GetItemDecryptedAsync(AuthenticationService.BackendTokenKey));
        Assert.Null(nav.LastNavigatedUri);
    }

    [Fact]
    public async Task SessionExpirationHttpHandler_On401OtherProtectedEndpoint_ShouldStillExpireSessionAndRedirect()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User { Username = "normal_user", Locked = UserLockStatus.None });

        var storage = new InMemorySecureSessionStorage();
        await storage.SetItemEncryptedAsync(AuthenticationService.BackendTokenKey, "expired-token");
        var nav = new TestNavigationManager("https://localhost/admsec/user");

        var handler = new SessionExpirationHttpHandler(sessionState, storage, nav)
        {
            InnerHandler = new DelegateHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized))
        };

        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
        var response = await client.GetAsync("api/users");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(sessionState.IsAuthenticated);
        Assert.Equal("/login?reason=expired", nav.LastNavigatedUri);
    }

    // =========================================================================
    // 4. AuthGuard (T3.5 / CA-03 / CA-08)
    // =========================================================================

    [Theory]
    [InlineData(typeof(MainView))]
    [InlineData(typeof(LoginView))]
    [InlineData(typeof(Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmUser.AdmUser))]
    public async Task AuthGuard_WhenPendingPasswordChangeAndNotChangePasswordRoute_ShouldRedirectAndKeepReadyFalse(Type targetPageType)
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User { Username = "pending_user", Locked = UserLockStatus.PendingPasswordChange });

        var storage = new InMemorySecureSessionStorage();
        await storage.SetItemEncryptedAsync(AuthenticationService.BackendTokenKey, "pending-token");
        var nav = new TestNavigationManager("https://localhost/");
        var validation = new FakeSessionValidationService();

        var guard = new InspectableAuthGuard(sessionState, nav, validation, storage, targetPageType);
        await guard.RunOnParametersSetAsync();

        Assert.False(guard.IsReady);
        Assert.Equal("/change-password", nav.LastNavigatedUri);
        Assert.Equal(0, validation.EnsureValidCallCount);
    }

    [Fact]
    public async Task AuthGuard_WhenPendingPasswordChangeOnChangePasswordViewWithToken_ShouldRenderWithoutEnsureValid()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User { Username = "pending_user", Locked = UserLockStatus.PendingPasswordChange });

        var storage = new InMemorySecureSessionStorage();
        await storage.SetItemEncryptedAsync(AuthenticationService.BackendTokenKey, "pending-token");
        var nav = new TestNavigationManager("https://localhost/change-password");
        var validation = new FakeSessionValidationService();

        var guard = new InspectableAuthGuard(sessionState, nav, validation, storage, typeof(ChangePasswordView));
        await guard.RunOnParametersSetAsync();

        Assert.True(guard.IsReady);
        Assert.Null(nav.LastNavigatedUri);
        Assert.Equal(0, validation.EnsureValidCallCount);
    }

    [Fact]
    public async Task AuthGuard_WhenPendingPasswordChangeOnChangePasswordViewWithoutToken_ShouldFailClosed()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User { Username = "pending_user", Locked = UserLockStatus.PendingPasswordChange });

        var storage = new InMemorySecureSessionStorage();
        // Token intencionalmente ausente
        var nav = new TestNavigationManager("https://localhost/change-password");
        var validation = new FakeSessionValidationService();

        var guard = new InspectableAuthGuard(sessionState, nav, validation, storage, typeof(ChangePasswordView));
        await guard.RunOnParametersSetAsync();

        Assert.False(guard.IsReady);
        Assert.True(validation.InvalidateCalled);
        Assert.Equal("/login?reason=expired", nav.LastNavigatedUri);
    }

    [Fact]
    public async Task AuthGuard_WhenNormalUserOnProtectedRoute_ShouldInvokeEnsureValid()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User { Username = "normal_user", Locked = UserLockStatus.None });

        var storage = new InMemorySecureSessionStorage();
        var nav = new TestNavigationManager("https://localhost/");
        var validation = new FakeSessionValidationService { EnsureValidResult = true };

        var guard = new InspectableAuthGuard(sessionState, nav, validation, storage, typeof(MainView));
        await guard.RunOnParametersSetAsync();

        Assert.True(guard.IsReady);
        Assert.Equal(1, validation.EnsureValidCallCount);
        Assert.Null(nav.LastNavigatedUri);
    }

    // =========================================================================
    // 5. LoginView (T3.4 / CA-01 / CA-02 / CA-06 / CA-08)
    // =========================================================================

    [Fact]
    public async Task LoginView_AfterSuccessfulLoginWithPendingUser_ShouldNavigateToChangePassword()
    {
        var sessionState = new SessionState();
        var nav = new TestNavigationManager("https://localhost/login");
        var auth = new FakeAuthenticationService
        {
            OnLogin = (_, _, _) =>
            {
                sessionState.SetUser(new User { Username = "pending_user", Locked = UserLockStatus.PendingPasswordChange });
                return Task.FromResult((true, string.Empty));
            }
        };

        var view = new InspectableLoginView(auth, sessionState, nav);
        view.RunOnInitialized();
        await view.SubmitAsync(new LoginBase.LoginCredentials { Username = "pending_user", Password = "TempPassword1!" });

        Assert.Equal("/change-password", nav.LastNavigatedUri);
        Assert.Null(view.ExposedErrorMessage);
    }

    [Fact]
    public async Task LoginView_AfterSuccessfulLoginWithNormalUser_ShouldNavigateToHome()
    {
        var sessionState = new SessionState();
        var nav = new TestNavigationManager("https://localhost/login");
        var auth = new FakeAuthenticationService
        {
            OnLogin = (_, _, _) =>
            {
                sessionState.SetUser(new User { Username = "normal_user", Locked = UserLockStatus.None });
                return Task.FromResult((true, string.Empty));
            }
        };

        var view = new InspectableLoginView(auth, sessionState, nav);
        view.RunOnInitialized();
        await view.SubmitAsync(new LoginBase.LoginCredentials { Username = "normal_user", Password = "Password1!" });

        Assert.Equal("/", nav.LastNavigatedUri);
    }

    [Fact]
    public async Task LoginView_On403LockedUser_ShouldDisplaySecurityLockMessageAndStayOnLogin()
    {
        const string expectedError = "El usuario se encuentra bloqueado por seguridad. Contacte al administrador del sistema.";
        var sessionState = new SessionState();
        var nav = new TestNavigationManager("https://localhost/login");
        var auth = new FakeAuthenticationService
        {
            OnLogin = (_, _, _) => Task.FromResult((false, expectedError))
        };

        var view = new InspectableLoginView(auth, sessionState, nav);
        view.RunOnInitialized();
        await view.SubmitAsync(new LoginBase.LoginCredentials { Username = "locked_user", Password = "Password1!" });

        Assert.Equal(expectedError, view.ExposedErrorMessage);
        Assert.Null(nav.LastNavigatedUri);
    }

    [Fact]
    public async Task LoginView_WithReasonPasswordChanged_ShouldRenderSuccessBanner()
    {
        var sessionState = new SessionState();
        var nav = new TestNavigationManager("https://localhost/login?reason=password-changed");

        var html = await RenderComponentAsync<LoginView>(services =>
        {
            services.AddSingleton(sessionState);
            services.AddSingleton<NavigationManager>(nav);
            services.AddSingleton<IAuthenticationService>(new FakeAuthenticationService());
            services.AddSingleton<IClientLogger>(new NoOpClientLogger());
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            services.AddSingleton<IJSRuntime>(new NoOpJsRuntime());
        });

        Assert.Contains("login-success-alert", html);
        Assert.Contains("Contraseña actualizada exitosamente. Inicia sesión con tu nueva contraseña.", html);
    }

    // =========================================================================
    // 6. ChangePasswordView (T3.7 / CA-04 / CA-06 / CA-08)
    // =========================================================================

    [Fact]
    public async Task ChangePasswordView_WhenPendingPasswordChange_ShouldShowBannerHideCancelAndShowLogout()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User
        {
            Username = "pending_user",
            Locked = UserLockStatus.PendingPasswordChange,
            AllowPasswordChange = true
        });
        var nav = new TestNavigationManager("https://localhost/change-password");

        var html = await RenderComponentAsync<ChangePasswordView>(services =>
        {
            services.AddSingleton(sessionState);
            services.AddSingleton<NavigationManager>(nav);
            services.AddSingleton<IAuthenticationService>(new FakeAuthenticationService());
            services.AddSingleton<IClientLogger>(new NoOpClientLogger());
        });

        Assert.Contains("pending-password-banner", html);
        Assert.Contains("Cambio de contraseña obligatorio", html);
        Assert.Contains("btn-pending-logout", html);
        Assert.Contains("Cerrar Sesión", html);
        Assert.DoesNotContain("href=\"/\"", html);
        Assert.DoesNotContain(">Cancelar<", html);
    }

    [Fact]
    public async Task ChangePasswordView_WhenNormalUser_ShouldHideBannerAndShowCancelLinkToHome()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User
        {
            Username = "normal_user",
            Locked = UserLockStatus.None,
            AllowPasswordChange = true
        });
        var nav = new TestNavigationManager("https://localhost/change-password");

        var html = await RenderComponentAsync<ChangePasswordView>(services =>
        {
            services.AddSingleton(sessionState);
            services.AddSingleton<NavigationManager>(nav);
            services.AddSingleton<IAuthenticationService>(new FakeAuthenticationService());
            services.AddSingleton<IClientLogger>(new NoOpClientLogger());
        });

        Assert.DoesNotContain("pending-password-banner", html);
        Assert.DoesNotContain("btn-pending-logout", html);
        Assert.Contains("href=\"/\"", html);
        Assert.Contains("Cancelar", html);
    }

    [Fact]
    public async Task ChangePasswordView_OnSuccessWhenPending_ShouldLogoutAndRedirectToLoginPasswordChanged()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User
        {
            Username = "pending_user",
            Locked = UserLockStatus.PendingPasswordChange,
            AllowPasswordChange = true
        });

        var nav = new TestNavigationManager("https://localhost/change-password");
        var auth = new FakeAuthenticationService
        {
            OnChangePassword = (_, _, _) => Task.FromResult((true, string.Empty)),
            OnLogout = () =>
            {
                sessionState.ClearUser();
                return Task.CompletedTask;
            }
        };

        var view = new InspectableChangePasswordView(sessionState, nav, auth);
        view.RunOnInitialized();
        view.SetModel("TempPass1!", "NewStrongPass2!", "NewStrongPass2!");

        await view.SubmitAsync();

        Assert.Equal(1, auth.LogoutCallCount);
        Assert.False(sessionState.IsAuthenticated);
        Assert.Equal("/login?reason=password-changed", nav.LastNavigatedUri);
    }

    [Fact]
    public async Task ChangePasswordView_OnSuccessWhenNormalUser_ShouldNotLogoutAndRedirectToHome()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User
        {
            Username = "normal_user",
            Locked = UserLockStatus.None,
            AllowPasswordChange = true
        });

        var nav = new TestNavigationManager("https://localhost/change-password");
        var auth = new FakeAuthenticationService
        {
            OnChangePassword = (_, _, _) => Task.FromResult((true, string.Empty))
        };

        var view = new InspectableChangePasswordView(sessionState, nav, auth);
        view.RunOnInitialized();
        view.SetModel("OldPass1!", "NewStrongPass2!", "NewStrongPass2!");

        await view.SubmitAsync();

        Assert.Equal(0, auth.LogoutCallCount);
        Assert.True(sessionState.IsAuthenticated);
        Assert.Equal("/", nav.LastNavigatedUri);
    }

    // =========================================================================
    // 7. MainLayout (T3.6 / CA-03 / CA-08)
    // =========================================================================

    [Fact]
    public async Task MainLayout_WhenPendingPasswordChange_ShouldDisableBrandLinkHideChangePasswordAndKeepLogout()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User
        {
            Username = "pending_user",
            Name = "Usuario Pendiente",
            Locked = UserLockStatus.PendingPasswordChange,
            AllowPasswordChange = true
        });

        var html = await RenderComponentAsync<MainLayout>(services =>
        {
            services.AddSingleton(sessionState);
            services.AddSingleton<NavigationManager>(new TestNavigationManager("https://localhost/change-password"));
            services.AddSingleton<IAuthenticationService>(new FakeAuthenticationService());
            services.AddSingleton<ISessionValidationService>(new FakeSessionValidationService());
            services.AddSingleton<IClientLogger>(new NoOpClientLogger());
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            services.AddSingleton<IJSRuntime>(new NoOpJsRuntime());
        });

        Assert.DoesNotContain("<a href=\"/\" class=\"brand\"", html);
        Assert.Contains("<span class=\"brand\"", html);
        Assert.DoesNotContain("btn-change-password", html);
        Assert.Contains("btn-logout", html);
        Assert.Contains("Cierre de Sesión", html);
    }

    [Fact]
    public async Task MainLayout_WhenNormalUser_ShouldShowBrandLinkChangePasswordAndLogout()
    {
        var sessionState = new SessionState();
        sessionState.SetUser(new User
        {
            Username = "normal_user",
            Name = "Usuario Normal",
            Locked = UserLockStatus.None,
            AllowPasswordChange = true
        });

        var html = await RenderComponentAsync<MainLayout>(services =>
        {
            services.AddSingleton(sessionState);
            services.AddSingleton<NavigationManager>(new TestNavigationManager("https://localhost/"));
            services.AddSingleton<IAuthenticationService>(new FakeAuthenticationService());
            services.AddSingleton<ISessionValidationService>(new FakeSessionValidationService());
            services.AddSingleton<IClientLogger>(new NoOpClientLogger());
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            services.AddSingleton<IJSRuntime>(new NoOpJsRuntime());
        });

        Assert.Contains("<a href=\"/\" class=\"brand\"", html);
        Assert.Contains("btn-change-password", html);
        Assert.Contains("Cambiar Clave", html);
        Assert.Contains("btn-logout", html);
    }

    // =========================================================================
    // Helpers de Renderizado y Fakes
    // =========================================================================

    private static async Task<string> RenderComponentAsync<TComponent>(Action<IServiceCollection> configureServices)
        where TComponent : IComponent
    {
        var services = new ServiceCollection();
        configureServices(services);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<TComponent>();
            return WebUtility.HtmlDecode(output.ToHtmlString());
        });
    }

#pragma warning disable BL0006
    private sealed class TestComponentRenderer : Renderer
    {
        public TestComponentRenderer()
            : base(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance)
        {
        }

        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public void Attach(IComponent component) => AssignRootComponentId(component);

        protected override void HandleException(Exception exception) => throw exception;

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;
    }
#pragma warning restore BL0006

    private sealed class InspectableAuthGuard : AuthGuardBase
    {
        public bool IsReady => _ready;

        public InspectableAuthGuard(
            SessionState sessionState,
            NavigationManager navigationManager,
            ISessionValidationService validationService,
            ISecureSessionStorageService storage,
            Type pageType)
        {
            SessionState = sessionState;
            NavigationManager = navigationManager;
            SessionValidationService = validationService;
            SessionStorage = storage;
            RouteData = new RouteData(pageType, new Dictionary<string, object?>());
        }

        public Task RunOnParametersSetAsync() => OnParametersSetAsync();
    }

    private sealed class InspectableLoginView : LoginViewBase
    {
        private readonly TestComponentRenderer _renderer = new();
        public string? ExposedErrorMessage => ErrorMessage;
        public string? ExposedSuccessMessage => SuccessMessage;

        public InspectableLoginView(
            IAuthenticationService authService,
            SessionState sessionState,
            NavigationManager navigationManager)
        {
            AuthService = authService;
            SessionState = sessionState;
            NavigationManager = navigationManager;
            Logger = new NoOpClientLogger();
            Configuration = new ConfigurationBuilder().Build();
            _renderer.Attach(this);
        }

        public void RunOnInitialized() => OnInitialized();
        public Task SubmitAsync(LoginBase.LoginCredentials credentials)
            => _renderer.Dispatcher.InvokeAsync(() => HandleLoginSubmitAsync(credentials));
    }

    private sealed class InspectableChangePasswordView : ChangePasswordViewBase
    {
        private readonly TestComponentRenderer _renderer = new();

        public InspectableChangePasswordView(
            SessionState sessionState,
            NavigationManager navigationManager,
            IAuthenticationService authService)
        {
            SessionState = sessionState;
            NavigationManager = navigationManager;
            AuthenticationService = authService;
            Logger = new NoOpClientLogger();
            _renderer.Attach(this);
        }

        public void RunOnInitialized() => OnInitialized();

        public void SetModel(string currentPassword, string newPassword, string confirmPassword)
        {
            Model.CurrentPassword = currentPassword;
            Model.NewPassword = newPassword;
            Model.ConfirmPassword = confirmPassword;
        }

        public Task SubmitAsync()
            => _renderer.Dispatcher.InvokeAsync(HandleChangePasswordAsync);
    }

    private sealed class FakeAuthenticationService : IAuthenticationService
    {
        public int LogoutCallCount { get; private set; }
        public Func<string, string, bool, Task<(bool Success, string ErrorMessage)>>? OnLogin { get; set; }
        public Func<string, string, string?, Task<(bool Success, string ErrorMessage)>>? OnChangePassword { get; set; }
        public Func<Task>? OnLogout { get; set; }

        public Task<(bool Success, string ErrorMessage)> LoginAsync(string username, string password, bool rememberMe = false)
            => OnLogin != null ? OnLogin(username, password, rememberMe) : Task.FromResult((true, string.Empty));

        public Task<(bool Success, string ErrorMessage)> ChangePasswordAsync(string currentPassword, string newPassword, string? verificationCode = null)
            => OnChangePassword != null ? OnChangePassword(currentPassword, newPassword, verificationCode) : Task.FromResult((true, string.Empty));

        public async Task LogoutAsync()
        {
            LogoutCallCount++;
            if (OnLogout != null)
            {
                await OnLogout();
            }
        }
    }

    private sealed class FakeSessionValidationService : ISessionValidationService
    {
        public bool EnsureValidResult { get; set; } = true;
        public int EnsureValidCallCount { get; private set; }
        public bool EstablishDefaultCalled { get; private set; }
        public bool EstablishSkipTokenCalled { get; private set; }
        public bool InvalidateCalled { get; private set; }

        public Task<bool> ValidateServerInstanceAsync() => Task.FromResult(EnsureValidResult);

        public Task<bool> EnsureValidAsync()
        {
            EnsureValidCallCount++;
            return Task.FromResult(EnsureValidResult);
        }

        public Task<bool> EstablishSessionAsync()
        {
            EstablishDefaultCalled = true;
            return Task.FromResult(true);
        }

        public Task<bool> EstablishSessionAsync(bool skipTokenValidation)
        {
            if (skipTokenValidation)
            {
                EstablishSkipTokenCalled = true;
            }
            else
            {
                EstablishDefaultCalled = true;
            }
            return Task.FromResult(true);
        }

        public Task InvalidateSessionAsync()
        {
            InvalidateCalled = true;
            return Task.CompletedTask;
        }
    }

    private sealed class DelegateHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public DelegateHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_responder(request));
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

        public ValueTask SetItemEncryptedAsync(string key, string value)
        {
            _store[key] = value;
            return ValueTask.CompletedTask;
        }

        public ValueTask<string?> GetItemDecryptedAsync(string key)
            => ValueTask.FromResult(_store.TryGetValue(key, out var val) ? val : null);

        public ValueTask SetItemEncryptedObjectAsync<T>(string key, T value)
        {
            _store[key] = JsonSerializer.Serialize(value);
            return ValueTask.CompletedTask;
        }

        public ValueTask<T?> GetItemDecryptedObjectAsync<T>(string key)
            => ValueTask.FromResult(_store.TryGetValue(key, out var raw) ? JsonSerializer.Deserialize<T>(raw) : default);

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

        private int _activeIdParent;

        public ValueTask SetActiveIdParentAsync(int idParent)
        {
            _activeIdParent = idParent;
            return ValueTask.CompletedTask;
        }

        public ValueTask<int> GetActiveIdParentAsync() => ValueTask.FromResult(_activeIdParent);
    }

    private sealed class NoOpClientLogger : IClientLogger
    {
        public Task LogInformationAsync(string message, string? source = null) => Task.CompletedTask;
        public Task LogWarningAsync(string message, string? source = null) => Task.CompletedTask;
        public Task LogErrorAsync(string message, Exception? ex = null, string? source = null) => Task.CompletedTask;
    }

    private sealed class NoOpJsRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            => ValueTask.FromResult(default(TValue)!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            => ValueTask.FromResult(default(TValue)!);
    }
}
