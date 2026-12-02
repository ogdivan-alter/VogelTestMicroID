using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Vogel.Client.Components;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;
using Vogel.Shared.Services;

namespace Vogel.Tests;

/// <summary>
/// Pruebas unitarias para AdmSystemStateService, AdmRoleStateService, AdmUserStateService y
/// ocultamiento defensivo de /admsec/system en SessionState, MainMenu y SecondaryMenu (Fase 8 - T8.4).
/// </summary>
public class ClientAdminStateAndMenuGuardTests
{
    // =========================================================================
    // Guards de Menú y SessionState para no-admins de MicroID (CA-01)
    // =========================================================================

    [Fact]
    public async Task SessionState_MainMenu_And_SecondaryMenu_WhenUserNotMicroIdAdmin_ShouldOmitSystemPrivilegeEvenIfAssigned()
    {
        var sessionState = new SessionState();
        var privilegesWithSystem = new List<Privilege>
        {
            new() { Id = 1, IdParent = 0, Codename = "adm", Title = "Administración", Order = 1, Access = FullAccess() },
            new() { Id = 3, IdParent = 1, Codename = "adm_sec", Title = "Seguridad", Action = "/admsec/menu", Order = 1, Access = FullAccess() },
            new() { Id = 205, IdParent = 3, Codename = "adm_system", Group = "Seguridad", Title = "Sistemas Soportados", Action = "/admsec/system", Order = 1, Access = FullAccess() },
            new() { Id = 206, IdParent = 3, Codename = "adm_role", Group = "Seguridad", Title = "Roles", Action = "/admsec/role", Order = 2, Access = FullAccess() }
        };

        // Usuario administrador de sistema satélite (IsSystemAdmin = true) con privilegio adm_system asignado,
        // pero sin condición de administrador del sistema base MICROID (IsMicroIdSystemAdmin = false)
        sessionState.SetUser(new User
        {
            Username = "non_admin_sys_user",
            IsSystemAdmin = true,
            IsMicroIdSystemAdmin = false,
            Privileges = privilegesWithSystem
        });

        Assert.False(sessionState.IsMicroIdSystemAdmin);
        Assert.Null(sessionState.GetPrivilege("adm_system"));
        Assert.Null(sessionState.GetPrivilegeByAction("/admsec/system"));
        Assert.False(sessionState.HasPrivilegeAccess("adm_system", PrivilegeAction.Read));
        Assert.False(sessionState.HasPrivilegeAccessByAction("/admsec/system", PrivilegeAction.Read));
        Assert.Equal("Negado", sessionState.PrivilegeFunction("adm_system"));
        Assert.True(sessionState.HasPrivilegeAccessByAction("/admsec/role", PrivilegeAction.Read));

        // MainMenu omite /admsec/system
        var mainMenu = new InspectableMainMenu(sessionState);
        var childrenOfSec = mainMenu.InspectSuboptions(3);
        Assert.Single(childrenOfSec);
        Assert.Equal("/admsec/role", childrenOfSec[0].Action);

        // SecondaryMenu omite /admsec/system
        var secondaryMenu = new InspectableSecondaryMenu(sessionState, new MockDataService(), new ConfigurationBuilder().Build(), idParent: 3);
        await secondaryMenu.LoadPrivilegesAsync();
        var renderedCards = secondaryMenu.InspectGroupedPrivileges().SelectMany(g => g.Value).ToList();
        Assert.Single(renderedCards);
        Assert.Equal("/admsec/role", renderedCards[0].Action);

        // Al promover a IsMicroIdSystemAdmin = true, ambos menús muestran /admsec/system
        sessionState.SetUser(new User
        {
            Username = "admin",
            IsMicroIdSystemAdmin = true,
            Privileges = privilegesWithSystem
        });

        Assert.True(sessionState.IsMicroIdSystemAdmin);
        Assert.True(sessionState.HasPrivilegeAccessByAction("/admsec/system", PrivilegeAction.Read));
        Assert.Equal(2, mainMenu.InspectSuboptions(3).Count);

        await secondaryMenu.LoadPrivilegesAsync();
        Assert.Equal(2, secondaryMenu.InspectGroupedPrivileges().SelectMany(g => g.Value).Count());
    }

    // =========================================================================
    // AdmSystemStateService
    // =========================================================================

    [Fact]
    public async Task AdmSystemStateService_WhenNotSystemAdmin_ShouldSkipHttpCallAndClearCatalog()
    {
        var handler = new QueueHandler();
        var session = CreateSession("/admsec/system", "adm_system", isSystemAdmin: false, canRead: true);
        var service = CreateSystemState(handler, session);

        await service.LoadAsync();

        Assert.Empty(handler.Requests);
        Assert.Empty(service.AllItems);
    }

    [Fact]
    public async Task AdmSystemStateService_FiltersCrudAndReactivate_ShouldWorkForSystemAdmin()
    {
        var sample = new SystemAdminListResponseDto
        {
            Total = 3,
            Items =
            [
                new SystemAdminItemDto { IdSystem = 1, Alias = "MICROID", Name = "MicroID Core", AuthOptions = ["self"], AllowSelfRegistration = false, Status = "A" },
                new SystemAdminItemDto { IdSystem = 2, Alias = "PORTAL", Name = "Portal Clientes", AuthOptions = ["self", "OIDC"], AllowSelfRegistration = true, Status = "A" },
                new SystemAdminItemDto { IdSystem = 3, Alias = "OLD_APP", Name = "Sistema Histórico", AuthOptions = ["LDAP"], AllowSelfRegistration = false, Status = "I" }
            ]
        };

        var handler = new QueueHandler(
            OkJson(sample),
            CreatedJson(new CreateSystemResponseDto { IdSystem = 4, Alias = "NEW", Status = "A", DateCreation = DateTimeOffset.UtcNow }),
            OkJson(sample),
            OkJson(new ReactivateSystemResponseDto { IdSystem = 3, Status = "A", DateModification = DateTimeOffset.UtcNow }),
            OkJson(sample));

        var session = CreateSession("/admsec/system", "adm_system", isSystemAdmin: true, canRead: true);
        var service = CreateSystemState(handler, session);

        await service.LoadAsync();
        Assert.Equal(3, service.TotalCount);
        Assert.Equal(2, service.ActiveCount);
        Assert.Equal(1, service.InactiveCount);
        Assert.Equal(2, service.FilteredItems.Count);

        service.SetSelfRegistrationFilter("TRUE");
        Assert.Single(service.FilteredItems);
        Assert.Equal("PORTAL", service.FilteredItems[0].Alias);

        service.ResetFilters();
        service.SetStatusFilter("I");
        Assert.Single(service.FilteredItems);
        Assert.Equal("OLD_APP", service.FilteredItems[0].Alias);

        var createRes = await service.CreateAsync(new CreateSystemRequestDto { Alias = "NEW", Name = "Nuevo", AuthOptions = ["self"] });
        Assert.True(createRes.Success);

        var reactRes = await service.ReactivateAsync(3);
        Assert.True(reactRes.Success);
        Assert.False(string.IsNullOrWhiteSpace(service.SuccessMessage));
    }

    // =========================================================================
    // AdmRoleStateService
    // =========================================================================

    [Fact]
    public async Task AdmRoleStateService_FiltersCrudAndNoReloadWithoutRead_ShouldWork()
    {
        var sample = new RoleAdminListResponseDto
        {
            SystemCode = "MICROID",
            IdSystem = 1,
            Total = 3,
            Items =
            [
                new RoleAdminItemDto { IdRole = 1, IdSystem = 1, Codename = "microid_admin", Name = "Admin", IsAdmin = true, Status = "A" },
                new RoleAdminItemDto { IdRole = 2, IdSystem = 1, Codename = "sec_op", Name = "Operador", IsAdmin = false, Status = "A" },
                new RoleAdminItemDto { IdRole = 3, IdSystem = 1, Codename = "old_role", Name = "Rol Antiguo", IsAdmin = false, Status = "I" }
            ]
        };

        var handler = new QueueHandler(OkJson(sample));
        var session = CreateSession("/admsec/role", "adm_role", isSystemAdmin: false, canRead: true);
        var service = CreateRoleState(handler, session);

        await service.LoadAsync();
        Assert.Equal(2, service.FilteredItems.Count);

        service.SetAdminTypeFilter("ADMIN");
        Assert.Single(service.FilteredItems);
        Assert.Equal("microid_admin", service.FilteredItems[0].Codename);

        service.SetAdminTypeFilter("STANDARD");
        Assert.Single(service.FilteredItems);
        Assert.Equal("sec_op", service.FilteredItems[0].Codename);

        // Usuario solo con Create (sin Read): CreateAsync no dispara GET de recarga
        var createOnlyHandler = new QueueHandler(
            CreatedJson(new CreateRoleResponseDto { IdRole = 9, IdSystem = 1, Status = "A", DateCreation = DateTimeOffset.UtcNow }));
        var createOnlySession = CreateSession("/admsec/role", "adm_role", isSystemAdmin: false, canRead: false, canCreate: true);
        var createOnlyService = CreateRoleState(createOnlyHandler, createOnlySession);

        var created = await createOnlyService.CreateAsync(new CreateRoleRequestDto { Codename = "r_new", Name = "Rol Nuevo" });
        Assert.True(created.Success);
        Assert.Single(createOnlyHandler.Requests);
        Assert.Equal(HttpMethod.Post, createOnlyHandler.Requests[0].Method);
    }

    // =========================================================================
    // AdmUserStateService
    // =========================================================================

    [Fact]
    public async Task AdmUserStateService_FiltersCrudAndZeroPasswordLogging_ShouldWork()
    {
        var sample = new UserAdminListResponseDto
        {
            SystemCode = "MICROID",
            IdSystem = 1,
            Total = 3,
            Items =
            [
                new UserAdminItemDto { IdUser = 1, Username = "admin", FirstName = "Admin", Sysauth = "self", Mfa = "NO", Email = "admin@vogel.local", Status = "A" },
                new UserAdminItemDto { IdUser = 2, Username = "sso.user", FirstName = "SSO", Sysauth = "OIDC", Mfa = "TOTP", Email = "sso@vogel.local", Status = "A" },
                new UserAdminItemDto { IdUser = 3, Username = "inactivo", FirstName = "Ex", Sysauth = "LDAP", Mfa = "NO", Email = "ex@vogel.local", Status = "I" }
            ]
        };

        var logger = new RecordingClientLogger();
        var handler = new QueueHandler(
            OkJson(sample),
            CreatedJson(new CreateUserResponseDto { IdUser = 4, Username = "nuevo", IdSystem = 1, IdUserSystem = 10, Status = "A", DateCreation = DateTimeOffset.UtcNow }),
            OkJson(sample));

        var session = CreateSession("/admsec/user", "adm_user", isSystemAdmin: false, canRead: true);
        var service = CreateUserState(handler, session, logger);

        await service.LoadAsync();
        Assert.Equal(2, service.FilteredItems.Count);

        service.SetSysauthFilter("OIDC");
        Assert.Single(service.FilteredItems);
        Assert.Equal("sso.user", service.FilteredItems[0].Username);

        const string plainSecret = "MySecretClientPass!2026";
        var created = await service.CreateAsync(new CreateUserRequestDto
        {
            Username = "nuevo",
            Password = plainSecret,
            Sysauth = "self",
            Mfa = "NO",
            FirstName = "Nuevo",
            Email = "nuevo@vogel.local"
        });

        Assert.True(created.Success);
        Assert.DoesNotContain(logger.Entries, e => e.Contains(plainSecret, StringComparison.Ordinal));
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static PrivilegeAccess FullAccess() => new()
    {
        Read = true,
        Create = true,
        Modify = true,
        Delete = true,
        Execute = true,
        Validate = true,
        Approve = true
    };

    private static SessionState CreateSession(
        string action,
        string codename,
        bool isSystemAdmin,
        bool canRead,
        bool canCreate = true)
    {
        var s = new SessionState();
        s.SetUser(new User
        {
            Username = "tester",
            IsMicroIdSystemAdmin = isSystemAdmin,
            Privileges =
            [
                new Privilege
                {
                    Id = 200,
                    Codename = codename,
                    Action = action,
                    Title = codename,
                    Access = new PrivilegeAccess { Read = canRead, Create = canCreate, Modify = true, Delete = true }
                }
            ]
        });
        return s;
    }

    private static AdmSystemStateService CreateSystemState(QueueHandler handler, SessionState session)
    {
        var storage = new MemStorage();
        storage.SetRaw(AuthenticationService.BackendTokenKey, "jwt-token");
        var svc = new AdmSystemStateService(
            new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5031/") },
            storage,
            new RecordingClientLogger(),
            session);
        svc.SetModuleCodename("adm_system");
        return svc;
    }

    private static AdmRoleStateService CreateRoleState(QueueHandler handler, SessionState session)
    {
        var storage = new MemStorage();
        storage.SetRaw(AuthenticationService.BackendTokenKey, "jwt-token");
        var svc = new AdmRoleStateService(
            new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5031/") },
            storage,
            new RecordingClientLogger(),
            session);
        svc.SetModuleCodename("adm_role");
        return svc;
    }

    private static AdmUserStateService CreateUserState(QueueHandler handler, SessionState session, RecordingClientLogger logger)
    {
        var storage = new MemStorage();
        storage.SetRaw(AuthenticationService.BackendTokenKey, "jwt-token");
        var svc = new AdmUserStateService(
            new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5031/") },
            storage,
            logger,
            session);
        svc.SetModuleCodename("adm_user");
        return svc;
    }

    private static HttpResponseMessage OkJson<T>(T value) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

    private static HttpResponseMessage CreatedJson<T>(T value) =>
        new(HttpStatusCode.Created) { Content = JsonContent.Create(value) };

    private sealed class InspectableMainMenu : MainMenuBase
    {
        public InspectableMainMenu(SessionState sessionState)
        {
            SessionState = sessionState;
            LoadMenuStructure();
        }

        public List<Privilege> InspectSuboptions(int parentId) => GetSuboptions(parentId);
    }

    private sealed class InspectableSecondaryMenu : SecondaryMenu
    {
        public InspectableSecondaryMenu(
            SessionState sessionState,
            IMockDataService mockData,
            IConfiguration config,
            int idParent)
        {
            SessionState = sessionState;
            MockDataService = mockData;
            Configuration = config;
            IdParent = idParent;
        }

        public Dictionary<string, List<Privilege>> InspectGroupedPrivileges() => _groupedPrivileges;
    }

    private sealed class QueueHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _queue = new(responses);
        public List<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_queue.Dequeue());
        }
    }

    private sealed class RecordingClientLogger : IClientLogger
    {
        public List<string> Entries { get; } = new();
        public Task LogInformationAsync(string message, string? source = null) { Entries.Add(message); return Task.CompletedTask; }
        public Task LogWarningAsync(string message, string? source = null) { Entries.Add(message); return Task.CompletedTask; }
        public Task LogErrorAsync(string message, Exception? exception = null, string? source = null) { Entries.Add(message); return Task.CompletedTask; }
    }

    private sealed class MemStorage : ISecureSessionStorageService
    {
        private readonly Dictionary<string, string> _map = new();
        private int _parent;
        public void SetRaw(string k, string v) => _map[k] = v;
        public ValueTask SetItemEncryptedAsync(string key, string value) { _map[key] = value; return ValueTask.CompletedTask; }
        public ValueTask SetItemEncryptedObjectAsync<T>(string key, T value) { _map[key] = System.Text.Json.JsonSerializer.Serialize(value); return ValueTask.CompletedTask; }
        public ValueTask<string?> GetItemDecryptedAsync(string key) => ValueTask.FromResult(_map.TryGetValue(key, out var v) ? v : null);
        public ValueTask<T?> GetItemDecryptedObjectAsync<T>(string key) => ValueTask.FromResult(_map.TryGetValue(key, out var v) ? System.Text.Json.JsonSerializer.Deserialize<T>(v) : default);
        public ValueTask RemoveItemAsync(string key) { _map.Remove(key); return ValueTask.CompletedTask; }
        public ValueTask ClearAsync() { _map.Clear(); return ValueTask.CompletedTask; }
        public ValueTask SetActiveIdParentAsync(int idParent) { _parent = idParent; return ValueTask.CompletedTask; }
        public ValueTask<int> GetActiveIdParentAsync() => ValueTask.FromResult(_parent);
    }
}
