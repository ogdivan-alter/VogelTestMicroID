using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Vogel.Server.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;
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

    [Fact]
    public async Task MockAuthProvider_ChangePasswordFromLockedP_ShouldRevokeRestrictedTokenImmediatelyServerSide()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        var provider = new MockAuthProviderService(mockData, sessionStore, NullLogger<MockAuthProviderService>.Instance);

        var initialLogin = await provider.LoginAsync(new LoginRequestDto
        {
            Username = "pending_pw_user",
            Password = "TempPass2026*"
        });

        Assert.True(initialLogin.Success);
        Assert.NotNull(initialLogin.Token);
        var restrictedToken = initialLogin.Token!;

        var changeOk = await provider.ChangePasswordAsync(
            restrictedToken,
            new ChangePasswordRequestDto
            {
                CurrentPassword = "TempPass2026*",
                NewPassword = "NewStrongPassword2026!"
            });

        Assert.True(changeOk.Success);
        Assert.Equal(StatusCodes.Status200OK, changeOk.StatusCode);

        // H-01: sin invocar LogoutAsync desde el cliente, el token restringido anterior
        // ya debe haber sido revocado en el servidor (401 Unauthorized) y no adquirir privilegios.
        var reuseOldToken = await provider.GetPrivilegesAsync(restrictedToken);
        Assert.False(reuseOldToken.Success);
        Assert.Equal(StatusCodes.Status401Unauthorized, reuseOldToken.StatusCode);
        Assert.Null(reuseOldToken.Data);
    }

    [Fact]
    public async Task MockAuthProvider_LoginAsync_WhenLockedValueIsUnknown_ShouldFailClosed403()
    {
        var inner = new MockDataService();
        var unknownLockData = new UnknownLockMockDataService(inner);
        var sessionStore = new MockSessionStore();
        var provider = new MockAuthProviderService(unknownLockData, sessionStore, NullLogger<MockAuthProviderService>.Instance);

        var result = await provider.LoginAsync(new LoginRequestDto
        {
            Username = "unknown_lock_user",
            Password = "SomePassword2026*"
        });

        Assert.False(result.Success);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(MockDataService.SecurityLockedMessage, result.Message);
        Assert.Null(result.User);
        Assert.Null(result.Token);
    }

    [Fact]
    public async Task MockSystemAdminAuth_WhenUserIsLockedPOrS_ShouldRejectWith403()
    {
        var mockData = new MockDataService();
        var sessionStore = new MockSessionStore();
        var authz = new MockSystemAdminAuthorizationService(
            mockData,
            sessionStore,
            NullLogger<MockSystemAdminAuthorizationService>.Instance);

        const string pendingToken = "vogel.mock_session_token.pending_admin_check";
        const string securityToken = "vogel.mock_session_token.security_admin_check";
        sessionStore.RegisterSession(pendingToken, "pending_pw_user");
        sessionStore.RegisterSession(securityToken, "locked_user");

        var pendingAuth = await authz.AuthorizeMicroIdSystemAdminAsync(pendingToken);
        Assert.False(pendingAuth.IsAuthorized);
        Assert.Equal(StatusCodes.Status403Forbidden, pendingAuth.StatusCode);
        Assert.False(await authz.IsMicroIdSystemAdminAsync(pendingToken, "pending_pw_user"));

        var securityAuth = await authz.AuthorizeConfiguredSystemAdminAsync(securityToken);
        Assert.False(securityAuth.IsAuthorized);
        Assert.Equal(StatusCodes.Status403Forbidden, securityAuth.StatusCode);
        Assert.False(await authz.IsConfiguredSystemAdminAsync(securityToken, "locked_user"));
    }

    private sealed class UnknownLockMockDataService(IMockDataService inner) : IMockDataService
    {
        public Task<LoginResponseDto> AuthenticateAsync(LoginRequestDto request)
            => Task.FromResult(new LoginResponseDto
            {
                Success = true,
                Message = "OK",
                User = new User
                {
                    Username = request.Username,
                    Name = "Unknown Lock User",
                    Locked = "X",
                    TypeAuthentication = "INTERNA",
                    AllowPasswordChange = true
                }
            });

        public Task<User?> GetUserByUsernameAsync(string username) => inner.GetUserByUsernameAsync(username);
        public Task<List<Privilege>> GetRootPrivilegesAsync() => inner.GetRootPrivilegesAsync();
        public Task<List<Privilege>> GetSubPrivilegesAsync(int parentId) => inner.GetSubPrivilegesAsync(parentId);
        public Task<Privilege?> GetPrivilegeByIdAsync(int id) => inner.GetPrivilegeByIdAsync(id);
        public Task<Privilege?> GetPrivilegeByCodenameAsync(string codename) => inner.GetPrivilegeByCodenameAsync(codename);
        public Task<BlockWork?> GetBlockWorkAsync(string codename) => inner.GetBlockWorkAsync(codename);
        public Task<(List<Dictionary<string, object>> Items, int TotalCount)> GetDetailDataPagedAsync(string blockWorkCodename, int pageNumber, int pageSize) => inner.GetDetailDataPagedAsync(blockWorkCodename, pageNumber, pageSize);
        public Task<List<SystemAdminItemDto>> GetSupportedSystemsAsync() => inner.GetSupportedSystemsAsync();
        public Task<List<RoleAdminItemDto>> GetRolesAsync() => inner.GetRolesAsync();
        public Task<List<UserAdminItemDto>> GetAdminUsersAsync() => inner.GetAdminUsersAsync();
        public Task<List<(int IdUser, int IdSystem)>> GetUserSystemLinksAsync() => inner.GetUserSystemLinksAsync();
        public Task<List<(int IdUser, int IdRole)>> GetUserRoleLinksAsync() => inner.GetUserRoleLinksAsync();
        public Task<bool> HasActiveMicroIdAdminRoleAsync(string username) => inner.HasActiveMicroIdAdminRoleAsync(username);
        public Task<bool> HasActiveSystemAdminRoleAsync(string username, int idSystem) => inner.HasActiveSystemAdminRoleAsync(username, idSystem);
        public Task<MockChangePasswordResult> ChangePasswordAsync(string username, string currentPassword, string newPassword) => inner.ChangePasswordAsync(username, currentPassword, newPassword);
        public Task<List<PrivilegeAdminItemDto>> GetAdminPrivilegesAsync(int? idSystem = null) => inner.GetAdminPrivilegesAsync(idSystem);
        public Task<List<(int IdRole, int IdPrivilege, PrivilegeAccessDto Access)>> GetRolePrivilegeLinksAsync(int? idRole = null) => inner.GetRolePrivilegeLinksAsync(idRole);
        public Task<MockDataOperationResult<List<UserRoleAssignmentItemDto>>> GetAssignableRolesAsync(int idSystem) => inner.GetAssignableRolesAsync(idSystem);
        public Task<MockDataOperationResult<UserRolesResponseDto>> GetUserRolesAsync(int idUser, int idSystem) => inner.GetUserRolesAsync(idUser, idSystem);
        public Task<MockDataOperationResult<SyncUserRolesResponseDto>> SyncUserRolesAsync(int idUser, int idSystem, SyncUserRolesRequestDto request) => inner.SyncUserRolesAsync(idUser, idSystem, request);
        public Task<MockDataOperationResult<RolePrivilegesTreeResponseDto>> GetRolePrivilegesTreeAsync(int idRole, int? expectedIdSystem = null) => inner.GetRolePrivilegesTreeAsync(idRole, expectedIdSystem);
        public Task<MockDataOperationResult<SyncRolePrivilegesResponseDto>> SyncRolePrivilegesAsync(int idRole, SyncRolePrivilegesRequestDto request, int? expectedIdSystem = null) => inner.SyncRolePrivilegesAsync(idRole, request, expectedIdSystem);
        public Task<MockDataOperationResult<int>> ReparentPrivilegesAsync(int idSystem, IReadOnlyList<PrivilegeReparentItemDto> reparentChanges) => inner.ReparentPrivilegesAsync(idSystem, reparentChanges);
        public Task<MockDataOperationResult<SyncPrivilegesHierarchyResponseDto>> SyncPrivilegesHierarchyAsync(int idSystem, SyncPrivilegesHierarchyRequestDto request) => inner.SyncPrivilegesHierarchyAsync(idSystem, request);
        public Task UpsertAdminUserAsync(UserAdminItemDto user, IEnumerable<int>? linkedSystemIds = null) => inner.UpsertAdminUserAsync(user, linkedSystemIds);
        public Task SetUserSystemLinkAsync(int idUser, int idSystem, bool isLinked) => inner.SetUserSystemLinkAsync(idUser, idSystem, isLinked);
        public Task UpsertRoleAsync(RoleAdminItemDto role) => inner.UpsertRoleAsync(role);
        public Task UpsertAdminPrivilegeAsync(PrivilegeAdminItemDto privilege) => inner.UpsertAdminPrivilegeAsync(privilege);
    }
}
