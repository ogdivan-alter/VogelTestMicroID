using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Vogel.Server.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Services;

namespace Vogel.Tests;

/// <summary>
/// Pruebas unitarias de <see cref="MockAuthProviderService"/>, <see cref="MockDataService"/>
/// y <see cref="UserLockStatus"/> para los estados de bloqueo 'N', 'P' y 'S' (Fase 4 - T4.2).
/// </summary>
public class MockAuthProviderLockedTests
{
    [Theory]
    [InlineData(null, "N", false, false)]
    [InlineData("", "N", false, false)]
    [InlineData(" ", "N", false, false)]
    [InlineData("n", "N", false, false)]
    [InlineData("P", "P", true, false)]
    [InlineData(" p ", "P", true, false)]
    [InlineData("S", "S", false, true)]
    [InlineData(" s ", "S", false, true)]
    public void UserLockStatus_Helpers_ShouldNormalizeAndEvaluateStates(
        string? input,
        string expectedNormalized,
        bool expectedPending,
        bool expectedSecurity)
    {
        Assert.Equal(expectedNormalized, UserLockStatus.Normalize(input));
        Assert.Equal(expectedPending, UserLockStatus.IsPendingPasswordChange(input));
        Assert.Equal(expectedSecurity, UserLockStatus.IsSecurityLocked(input));
    }

    [Fact]
    public async Task MockDataService_AuthenticateAsync_WithLockedS_ShouldFailWithSecurityMessageOnlyWhenPasswordMatches()
    {
        var mockData = new MockDataService();

        // Con contraseña incorrecta: no debe filtrar que el usuario está bloqueado
        var wrongPassword = await mockData.AuthenticateAsync(new LoginRequestDto
        {
            Username = "locked_user",
            Password = "WrongPassword!"
        });
        Assert.False(wrongPassword.Success);
        Assert.Null(wrongPassword.User);
        Assert.Equal("Usuario o Clave incorrectos", wrongPassword.Message);

        // Con contraseña correcta: debe rechazar por bloqueo de seguridad
        var validPassword = await mockData.AuthenticateAsync(new LoginRequestDto
        {
            Username = "locked_user",
            Password = "Locked2026*"
        });
        Assert.False(validPassword.Success);
        Assert.Null(validPassword.User);
        Assert.Equal(MockDataService.SecurityLockedMessage, validPassword.Message);
    }

    [Fact]
    public async Task MockAuthProvider_LoginAsync_WithLockedS_ShouldReturn403Forbidden()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        var provider = new MockAuthProviderService(mockData, sessionStore, NullLogger<MockAuthProviderService>.Instance);

        var result = await provider.LoginAsync(new LoginRequestDto
        {
            Username = "locked_user",
            Password = "Locked2026*"
        });

        Assert.False(result.Success);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(MockDataService.SecurityLockedMessage, result.Message);
        Assert.Null(result.User);
        Assert.Null(result.Token);
    }

    [Fact]
    public async Task MockAuthProvider_LockedS_GetPrivilegesAndChangePassword_ShouldReturn403Forbidden()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        var provider = new MockAuthProviderService(mockData, sessionStore, NullLogger<MockAuthProviderService>.Instance);

        const string existingToken = "vogel.mock_session_token.locked_s_test";
        sessionStore.RegisterSession(existingToken, "locked_user");

        var privilegesResult = await provider.GetPrivilegesAsync(existingToken);
        Assert.False(privilegesResult.Success);
        Assert.Equal(StatusCodes.Status403Forbidden, privilegesResult.StatusCode);
        Assert.Null(privilegesResult.Data);

        var changePwResult = await provider.ChangePasswordAsync(
            existingToken,
            new ChangePasswordRequestDto
            {
                CurrentPassword = "Locked2026*",
                NewPassword = "NewStrongPassword2026!"
            });

        Assert.False(changePwResult.Success);
        Assert.Equal(StatusCodes.Status403Forbidden, changePwResult.StatusCode);
        Assert.Equal(MockDataService.SecurityLockedMessage, changePwResult.Response.Message);
    }

    [Fact]
    public async Task MockAuthProvider_LockedP_FullLifecycle_ShouldRestrictThenUnlockOnPasswordChangeAndReloginWithPrivileges()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        var provider = new MockAuthProviderService(mockData, sessionStore, NullLogger<MockAuthProviderService>.Instance);

        // 1. Login inicial con locked = 'P' -> 200 OK restringido
        var initialLogin = await provider.LoginAsync(new LoginRequestDto
        {
            Username = "pending_pw_user",
            Password = "TempPass2026*"
        });

        Assert.True(initialLogin.Success);
        Assert.Equal(StatusCodes.Status200OK, initialLogin.StatusCode);
        Assert.NotNull(initialLogin.Token);
        Assert.NotNull(initialLogin.User);
        Assert.Equal(UserLockStatus.PendingPasswordChange, initialLogin.User!.Locked);
        Assert.True(initialLogin.User.IsPendingPasswordChange);
        Assert.Empty(initialLogin.User.Privileges);
        Assert.False(initialLogin.User.IsSystemAdmin);
        Assert.False(initialLogin.User.IsMicroIdSystemAdmin);
        Assert.True(initialLogin.User.AllowPasswordChange);

        // 2. GetPrivilegesAsync debe rechazarse con 403 mientras esté en 'P'
        var blockedPrivileges = await provider.GetPrivilegesAsync(initialLogin.Token!);
        Assert.False(blockedPrivileges.Success);
        Assert.Equal(StatusCodes.Status403Forbidden, blockedPrivileges.StatusCode);
        Assert.Null(blockedPrivileges.Data);

        // 3. ChangePasswordAsync con contraseña actual incorrecta -> 401 y sigue en 'P'
        var wrongCurrentPw = await provider.ChangePasswordAsync(
            initialLogin.Token,
            new ChangePasswordRequestDto
            {
                CurrentPassword = "WrongTempPassword!",
                NewPassword = "NewStrongPassword2026!"
            });
        Assert.False(wrongCurrentPw.Success);
        Assert.Equal(StatusCodes.Status401Unauthorized, wrongCurrentPw.StatusCode);

        var stillPending = await mockData.GetUserByUsernameAsync("pending_pw_user");
        Assert.NotNull(stillPending);
        Assert.True(stillPending!.IsPendingPasswordChange);

        // 4. ChangePasswordAsync con contraseña actual correcta -> 200 y transición 'P' -> 'N'
        var changeOk = await provider.ChangePasswordAsync(
            initialLogin.Token,
            new ChangePasswordRequestDto
            {
                CurrentPassword = "TempPass2026*",
                NewPassword = "NewStrongPassword2026!"
            });
        Assert.True(changeOk.Success);
        Assert.Equal(StatusCodes.Status200OK, changeOk.StatusCode);
        Assert.True(changeOk.Response.Success);

        // 5. Logout de la sesión restringida e intento con clave anterior -> 401
        await provider.LogoutAsync(initialLogin.Token);
        var oldPwLogin = await provider.LoginAsync(new LoginRequestDto
        {
            Username = "pending_pw_user",
            Password = "TempPass2026*"
        });
        Assert.False(oldPwLogin.Success);
        Assert.Equal(StatusCodes.Status401Unauthorized, oldPwLogin.StatusCode);

        // 6. Re-login con la nueva clave -> 200 con locked = 'N' y privilegios completos
        var relogin = await provider.LoginAsync(new LoginRequestDto
        {
            Username = "pending_pw_user",
            Password = "NewStrongPassword2026!"
        });
        Assert.True(relogin.Success);
        Assert.Equal(StatusCodes.Status200OK, relogin.StatusCode);
        Assert.NotNull(relogin.Token);
        Assert.NotNull(relogin.User);
        Assert.Equal(UserLockStatus.None, relogin.User!.Locked);
        Assert.False(relogin.User.IsPendingPasswordChange);
        Assert.NotEmpty(relogin.User.Privileges);

        // 7. GetPrivilegesAsync ahora permitido -> 200 OK
        var unlockedPrivileges = await provider.GetPrivilegesAsync(relogin.Token!);
        Assert.True(unlockedPrivileges.Success);
        Assert.Equal(StatusCodes.Status200OK, unlockedPrivileges.StatusCode);
        Assert.NotNull(unlockedPrivileges.Data);
        Assert.NotEmpty(unlockedPrivileges.Data!.Privileges);
    }

    [Fact]
    public async Task MockAuthProvider_LockedN_NormalOperationAndPasswordChange_ShouldSucceedWithoutRegression()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        var provider = new MockAuthProviderService(mockData, sessionStore, NullLogger<MockAuthProviderService>.Instance);

        var login = await provider.LoginAsync(new LoginRequestDto
        {
            Username = "admin",
            Password = "Vogel2026*"
        });

        Assert.True(login.Success);
        Assert.Equal(StatusCodes.Status200OK, login.StatusCode);
        Assert.NotNull(login.User);
        Assert.Equal(UserLockStatus.None, login.User!.Locked);
        Assert.NotEmpty(login.User.Privileges);

        var privileges = await provider.GetPrivilegesAsync(login.Token!);
        Assert.True(privileges.Success);
        Assert.Equal(StatusCodes.Status200OK, privileges.StatusCode);

        var changePw = await provider.ChangePasswordAsync(
            login.Token,
            new ChangePasswordRequestDto
            {
                CurrentPassword = "Vogel2026*",
                NewPassword = "AdminNewPass2026*"
            });
        Assert.True(changePw.Success);
        Assert.Equal(StatusCodes.Status200OK, changePw.StatusCode);

        var relogin = await provider.LoginAsync(new LoginRequestDto
        {
            Username = "admin",
            Password = "AdminNewPass2026*"
        });
        Assert.True(relogin.Success);
        Assert.Equal(UserLockStatus.None, relogin.User!.Locked);
    }
}
