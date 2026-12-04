using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Vogel.Server.Models.MicroId;
using Vogel.Server.Services;
using Vogel.Server.Services.MicroId;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;

namespace Vogel.Tests;

/// <summary>
/// Pruebas unitarias de <see cref="MicroIdAuthService"/> para la máquina de estados <c>locked</c>
/// ('N', 'P', 'S') y el contrato actualizado de <c>POST /user/changepw</c> con <c>username</c> (Fase 4 - T4.1).
/// </summary>
public class MicroIdAuthServiceLockedTests
{
    private const string SecurityLockedMessage =
        "El usuario se encuentra bloqueado por seguridad. Contacte al administrador del sistema.";

    private static string BuildUnsignedJwt(string preferredUsername)
    {
        var header = Base64UrlEncode("""{"alg":"RS256","typ":"JWT"}""");
        var payload = Base64UrlEncode(JsonSerializer.Serialize(new { preferred_username = preferredUsername, sub = "uid-100" }));
        return $"{header}.{payload}.sig";
    }

    private static string Base64UrlEncode(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    [Fact]
    public async Task LoginAsync_WhenMicroIdReturnsErrUserLocked403_ShouldReturn403WithSecurityMessage()
    {
        var api = new RecordingMicroIdApiClient();
        api.Enqueue(new MicroIdApiResult<MicroIdLoginResponse>(
            HttpStatusCode.Forbidden,
            MicroIdResponseCodes.UserLocked,
            "Usuario bloqueado en MicroID",
            null));

        var adminSpy = new SpySystemAdminAuthorizationService();
        var service = new MicroIdAuthService(api, adminSpy, NullLogger<MicroIdAuthService>.Instance);

        var result = await service.LoginAsync(new LoginRequestDto
        {
            Username = "locked_user",
            Password = "Locked2026*"
        });

        Assert.False(result.Success);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(SecurityLockedMessage, result.Message);
        Assert.Null(result.User);
        Assert.Null(result.Token);
        Assert.Single(api.Calls);
        Assert.Equal("login", api.Calls[0].Endpoint);
        Assert.Equal(0, adminSpy.TotalCalls);
    }

    [Fact]
    public async Task LoginAsync_WhenMicroIdReturns200WithLockedS_ShouldFailClosed403()
    {
        var jwt = BuildUnsignedJwt("locked_user");
        var api = new RecordingMicroIdApiClient();
        api.Enqueue(new MicroIdApiResult<MicroIdLoginResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdLoginResponse(jwt, null, Array.Empty<PrivilegeNodeDto>(), UserLockStatus.Security)));

        var adminSpy = new SpySystemAdminAuthorizationService();
        var service = new MicroIdAuthService(api, adminSpy, NullLogger<MicroIdAuthService>.Instance);

        var result = await service.LoginAsync(new LoginRequestDto
        {
            Username = "locked_user",
            Password = "Locked2026*"
        });

        Assert.False(result.Success);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(SecurityLockedMessage, result.Message);
        Assert.Null(result.User);
        Assert.Null(result.Token);
        Assert.Single(api.Calls);
        Assert.Equal(0, adminSpy.TotalCalls);
    }

    [Fact]
    public async Task LoginAsync_WhenMicroIdReturnsUnknownLockedValue_ShouldFailClosed403()
    {
        var jwt = BuildUnsignedJwt("unknown_lock_user");
        var api = new RecordingMicroIdApiClient();
        api.Enqueue(new MicroIdApiResult<MicroIdLoginResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdLoginResponse(jwt, null, Array.Empty<PrivilegeNodeDto>(), "X")));

        var adminSpy = new SpySystemAdminAuthorizationService(returnTrue: true);
        var service = new MicroIdAuthService(api, adminSpy, NullLogger<MicroIdAuthService>.Instance);

        var result = await service.LoginAsync(new LoginRequestDto
        {
            Username = "unknown_lock_user",
            Password = "SomePassword2026*"
        });

        Assert.False(result.Success);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(SecurityLockedMessage, result.Message);
        Assert.Null(result.User);
        Assert.Null(result.Token);
        Assert.Single(api.Calls);
        Assert.Equal(0, adminSpy.TotalCalls);
    }

    [Fact]
    public async Task LoginAsync_WhenLockedIsP_ShouldReturn200RestrictedUserWithoutCallingUserGetOrAdminServices()
    {
        var jwt = BuildUnsignedJwt("pending_user");
        var api = new RecordingMicroIdApiClient();
        api.Enqueue(new MicroIdApiResult<MicroIdLoginResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdLoginResponse(jwt, "refresh-token", Array.Empty<PrivilegeNodeDto>(), UserLockStatus.PendingPasswordChange)));

        var adminSpy = new SpySystemAdminAuthorizationService(returnTrue: true);
        var service = new MicroIdAuthService(api, adminSpy, NullLogger<MicroIdAuthService>.Instance);

        var result = await service.LoginAsync(new LoginRequestDto
        {
            Username = "pending_user",
            Password = "TempPassword2026*"
        });

        Assert.True(result.Success);
        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        Assert.Equal(jwt, result.Token);
        Assert.NotNull(result.User);
        Assert.Equal("pending_user", result.User!.Username);
        Assert.Equal(UserLockStatus.PendingPasswordChange, result.User.Locked);
        Assert.True(result.User.IsPendingPasswordChange);
        Assert.False(result.User.IsSecurityLocked);
        Assert.Empty(result.User.Privileges);
        Assert.False(result.User.IsMicroIdSystemAdmin);
        Assert.False(result.User.IsSystemAdmin);
        Assert.True(result.User.AllowPasswordChange);
        Assert.Equal("INTERNA", result.User.TypeAuthentication);

        // Fail-closed: no debe invocar /user/get ni servicios de autorización admin
        Assert.Single(api.Calls);
        Assert.Equal("login", api.Calls[0].Endpoint);
        Assert.DoesNotContain(api.Calls, c => c.Endpoint.Equals("user/get", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, adminSpy.TotalCalls);
    }

    [Fact]
    public async Task LoginAsync_WhenLockedIsN_ShouldReturn200FullUserWithPrivilegesAndLockedN()
    {
        var jwt = BuildUnsignedJwt("normal_user");
        var nodes = new[]
        {
            new PrivilegeNodeDto(
                IdPrivilege: 1,
                IdParent: 0,
                Codename: "administracion",
                GroupName: "General",
                Title: "Administración",
                Action: "/work/demo",
                Icon: "icons/work.svg",
                Access: new MicroIdPrivilegeAccess(Read: true, Execute: true))
        };

        var api = new RecordingMicroIdApiClient();
        api.Enqueue(new MicroIdApiResult<MicroIdLoginResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new MicroIdLoginResponse(jwt, null, nodes, UserLockStatus.None)));
        api.Enqueue(new MicroIdApiResult<UserDetailResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "OK",
            new UserDetailResponse
            {
                IdUser = 10,
                Username = "normal_user",
                FirstName = "Normal",
                LastName = "User",
                Sysauth = "self",
                Locked = UserLockStatus.None,
                Status = "A"
            }));

        var adminSpy = new SpySystemAdminAuthorizationService(returnTrue: false);
        var service = new MicroIdAuthService(api, adminSpy, NullLogger<MicroIdAuthService>.Instance);

        var result = await service.LoginAsync(new LoginRequestDto
        {
            Username = "normal_user",
            Password = "ValidPassword2026*"
        });

        Assert.True(result.Success);
        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        Assert.NotNull(result.User);
        Assert.Equal(UserLockStatus.None, result.User!.Locked);
        Assert.False(result.User.IsPendingPasswordChange);
        Assert.False(result.User.IsSecurityLocked);
        Assert.Equal("Normal User", result.User.Name);
        Assert.Single(result.User.Privileges);
        Assert.Equal(2, api.Calls.Count);
        Assert.Equal("login", api.Calls[0].Endpoint);
        Assert.Equal("user/get", api.Calls[1].Endpoint);
        Assert.True(adminSpy.TotalCalls > 0);
    }

    [Fact]
    public async Task ChangePasswordAsync_ShouldSendUsernameFromJwtDirectlyToUserChangepwWithoutCallingUserGet()
    {
        var jwt = BuildUnsignedJwt("jdoe_pending");
        var api = new RecordingMicroIdApiClient();
        api.Enqueue(new MicroIdApiResult<MicroIdChangePasswordResponse>(
            HttpStatusCode.OK,
            MicroIdResponseCodes.Success,
            "Operación ejecutada exitosamente",
            new MicroIdChangePasswordResponse(15, true, DateTimeOffset.UtcNow, UserLockStatus.None)));

        var service = new MicroIdAuthService(api, NullLogger<MicroIdAuthService>.Instance);

        var result = await service.ChangePasswordAsync(
            jwt,
            new ChangePasswordRequestDto
            {
                CurrentPassword = "TempPassword2026*",
                NewPassword = "NewStrongPassword2026!"
            });

        Assert.True(result.Success);
        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        Assert.True(result.Response.Success);

        // Debe invocar directamente user/changepw sin pasar por user/get
        Assert.Single(api.Calls);
        Assert.Equal("user/changepw", api.Calls[0].Endpoint);
        Assert.Equal(jwt, api.Calls[0].BearerToken);
        var sentPayload = Assert.IsType<MicroIdChangePasswordRequest>(api.Calls[0].Payload);
        Assert.Equal("jdoe_pending", sentPayload.Username);
        Assert.Equal("TempPassword2026*", sentPayload.CurrentPassword);
        Assert.Equal("NewStrongPassword2026!", sentPayload.NewPassword);
    }

    [Fact]
    public async Task ChangePasswordAsync_WhenMicroIdReturnsErrUserLocked_ShouldReturn403()
    {
        var jwt = BuildUnsignedJwt("locked_user");
        var api = new RecordingMicroIdApiClient();
        api.Enqueue(new MicroIdApiResult<MicroIdChangePasswordResponse>(
            HttpStatusCode.Forbidden,
            MicroIdResponseCodes.UserLocked,
            "Usuario bloqueado",
            null));

        var service = new MicroIdAuthService(api, NullLogger<MicroIdAuthService>.Instance);

        var result = await service.ChangePasswordAsync(
            jwt,
            new ChangePasswordRequestDto
            {
                CurrentPassword = "OldPassword2026*",
                NewPassword = "NewPassword2026!"
            });

        Assert.False(result.Success);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(SecurityLockedMessage, result.Response.Message);
    }

    [Fact]
    public async Task ChangePasswordAsync_WhenMicroIdReturnsErrAuthFailed_ShouldReturn401()
    {
        var jwt = BuildUnsignedJwt("pending_user");
        var api = new RecordingMicroIdApiClient();
        api.Enqueue(new MicroIdApiResult<MicroIdChangePasswordResponse>(
            HttpStatusCode.Unauthorized,
            MicroIdResponseCodes.AuthFailed,
            "La contraseña actual es incorrecta.",
            null));

        var service = new MicroIdAuthService(api, NullLogger<MicroIdAuthService>.Instance);

        var result = await service.ChangePasswordAsync(
            jwt,
            new ChangePasswordRequestDto
            {
                CurrentPassword = "WrongPassword!",
                NewPassword = "NewPassword2026!"
            });

        Assert.False(result.Success);
        Assert.Equal(StatusCodes.Status401Unauthorized, result.StatusCode);
        Assert.Contains("contraseña actual", result.Response.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ChangePasswordAsync_WhenMicroIdReturnsErrPasswordPolicy_ShouldReturn400()
    {
        var jwt = BuildUnsignedJwt("pending_user");
        var api = new RecordingMicroIdApiClient();
        api.Enqueue(new MicroIdApiResult<MicroIdChangePasswordResponse>(
            HttpStatusCode.UnprocessableEntity,
            MicroIdResponseCodes.PasswordPolicy,
            "La contraseña no cumple la política del IdP.",
            null));

        var service = new MicroIdAuthService(api, NullLogger<MicroIdAuthService>.Instance);

        var result = await service.ChangePasswordAsync(
            jwt,
            new ChangePasswordRequestDto
            {
                CurrentPassword = "TempPassword2026*",
                NewPassword = "weak"
            });

        Assert.False(result.Success);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
        Assert.Contains("política", result.Response.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetPrivilegesAsync_WhenMicroIdReturnsErrUserLocked_ShouldReturn403()
    {
        var jwt = BuildUnsignedJwt("pending_user");
        var api = new RecordingMicroIdApiClient();
        api.Enqueue(new MicroIdApiResult<AuthValidateResponse>(
            HttpStatusCode.Forbidden,
            MicroIdResponseCodes.UserLocked,
            "Usuario bloqueado",
            null));

        var service = new MicroIdAuthService(api, NullLogger<MicroIdAuthService>.Instance);

        var result = await service.GetPrivilegesAsync(jwt);

        Assert.False(result.Success);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Null(result.Data);
        Assert.NotNull(result.Error);
        Assert.Equal(StatusCodes.Status403Forbidden, result.Error!.Status);
    }

    private sealed record RecordedCall(string Endpoint, object? Payload, string? BearerToken);

    private sealed class RecordingMicroIdApiClient : IMicroIdApiClient
    {
        private readonly Queue<object> _responses = new();
        public List<RecordedCall> Calls { get; } = new();

        public void Enqueue<T>(MicroIdApiResult<T> response) => _responses.Enqueue(response);

        public Task<MicroIdApiResult<TResponse>> PostAsync<TRequest, TResponse>(
            string relativeEndpoint,
            TRequest data,
            string? bearerToken = null,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(new RecordedCall(relativeEndpoint, data, bearerToken));
            if (_responses.Count == 0)
            {
                throw new InvalidOperationException($"No hay respuesta encolada para '{relativeEndpoint}'.");
            }

            return Task.FromResult((MicroIdApiResult<TResponse>)_responses.Dequeue());
        }
    }

    private sealed class SpySystemAdminAuthorizationService(bool returnTrue = false) : ISystemAdminAuthorizationService
    {
        public int TotalCalls { get; private set; }

        public Task<bool> IsMicroIdSystemAdminAsync(string token, string? username = null, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(returnTrue);
        }

        public Task<SystemAdminAuthorizationResult> AuthorizeMicroIdSystemAdminAsync(string token, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new SystemAdminAuthorizationResult(returnTrue, returnTrue ? 200 : 403, null));
        }

        public Task<bool> IsConfiguredSystemAdminAsync(string token, string? username = null, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(returnTrue);
        }

        public Task<SystemAdminAuthorizationResult> AuthorizeConfiguredSystemAdminAsync(string token, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new SystemAdminAuthorizationResult(returnTrue, returnTrue ? 200 : 403, null));
        }

        public Task<TargetSystemResolutionResult> AuthorizeAndResolveTargetSystemAsync(string token, int? requestedSystemId, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new TargetSystemResolutionResult(returnTrue, returnTrue ? 200 : 403, 1, null));
        }
    }
}
