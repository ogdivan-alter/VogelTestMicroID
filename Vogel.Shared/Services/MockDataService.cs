using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Shared.Services;

/// <summary>
/// Proveedor de datos simulados para el proyecto Vogel.
/// Proporciona usuarios, estructura de privilegios, sistemas soportados, roles y bloques de trabajo para demostración y pruebas.
/// </summary>
public class MockDataService : IMockDataService
{
    public const int MicroIdBaseSystemId = 1;
    public const string MicroIdBaseSystemAlias = "MICROID";
    public const string SecurityLockedMessage = "El usuario se encuentra bloqueado por seguridad. Contacte al administrador del sistema.";

    private sealed class MockUserRecord(User user, string password)
    {
        public User User { get; } = user;
        public string Password { get; set; } = password;
    }

    private readonly object _usersLock = new();
    private readonly List<MockUserRecord> _mockUsers;
    private readonly List<Privilege> _mockPrivileges;
    private readonly List<Privilege> _defaultSecurityPrivileges;
    private readonly List<BlockWork> _mockBlockWorks;
    private readonly List<Dictionary<string, object>> _mockDetailRecords;
    private readonly List<SystemAdminItemDto> _mockSystems;
    private readonly List<RoleAdminItemDto> _mockRoles;
    private readonly List<UserAdminItemDto> _mockAdminUsers;
    private readonly List<(int IdUser, int IdSystem)> _mockUserSystemLinks;
    private readonly List<(int IdUser, int IdRole)> _mockUserRoleLinks;

    public MockDataService()
    {
        var seedDate = new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

        // 1. Definición de privilegios del escenario DEMO
        // Se preserva intacta para no alterar las pruebas existentes de jerarquía y menús.
        _mockPrivileges = new List<Privilege>
        {
            // Opción Raíz: Administración (IdParent = 0)
            new Privilege
            {
                Id = 1,
                IdParent = 0,
                Codename = "administracion",
                Title = "Administración",
                Action = string.Empty,
                Icon = "icons/roles.svg",
                Order = 1,
                Access = new PrivilegeAccess { Read = true, Execute = true }
            },

            // Subopciones de Administración (IdParent = 1)
            new Privilege
            {
                Id = 201,
                IdParent = 1,
                Codename = "sub_2_1",
                Title = "Menú Secundario",
                Action = "menu/sub_2_1",
                Icon = "icons/roles.svg",
                Order = 1,
                Access = new PrivilegeAccess { Read = true, Execute = true }
            },
            new Privilege
            {
                Id = 202,
                IdParent = 1,
                Codename = "demo_form",
                Title = "Formulario Demo",
                Action = "/demo/form",
                Icon = "icons/users.svg",
                Order = 2,
                Access = new PrivilegeAccess { Read = true, Execute = true }
            },
            new Privilege
            {
                Id = 203,
                IdParent = 1,
                Codename = "blockwork_demo",
                Title = "Vista de Trabajo",
                Action = "/work/blockwork-demo",
                Icon = "icons/work.svg",
                Order = 3,
                Access = new PrivilegeAccess { Read = true, Execute = true }
            },

            // Privilegios para el menú secundario de "sub_2_1" (IdParent = 201)
            // Grupo: Operaciones
            new Privilege
            {
                Id = 2011,
                IdParent = 201,
                Codename = "blockwork_demo",
                Group = "Operaciones",
                Title = "Gestión Principal",
                Action = "work/blockwork-demo",
                Icon = "icons/work.svg",
                Order = 1,
                Access = new PrivilegeAccess
                {
                    Read = true,
                    Create = true,
                    Modify = true,
                    Delete = true,
                    Validate = true,
                    Execute = true,
                    Approve = true
                }
            },
            new Privilege
            {
                Id = 2012,
                IdParent = 201,
                Codename = "op_secundaria",
                Group = "Operaciones",
                Title = "Operación Secundaria",
                Action = "work/auto/op-secundaria",
                Icon = "icons/op2.svg",
                Order = 2,
                Access = new PrivilegeAccess { Read = true, Execute = true }
            },
            new Privilege
            {
                Id = 2013,
                IdParent = 201,
                Codename = "rep_diario",
                Group = "Reportes",
                Title = "Reporte Diario",
                Action = "reports/daily",
                Icon = "icons/rep_daily.svg",
                Order = 1,
                Access = new PrivilegeAccess { Read = true, Execute = true }
            },
            new Privilege
            {
                Id = 2014,
                IdParent = 201,
                Codename = "rep_mensual",
                Group = "Reportes",
                Title = "Reporte Mensual",
                Action = "reports/monthly",
                Icon = "icons/rep_monthly.svg",
                Order = 2,
                Access = new PrivilegeAccess { Read = true, Execute = true }
            }
        };

        // Privilegios de Administración / Seguridad (Id = 3 corresponde a AdmSecurityMenu /admsec/menu).
        // Se asignan por usuario para configurar matrices RBAC diferenciadas sin alterar _mockPrivileges.
        _defaultSecurityPrivileges = new List<Privilege>
        {
            CreateAdmSecurityMenuPrivilege(),
            CreateAdmPrivPrivilege(read: true, create: true, modify: true, delete: true),
            CreateAdmSystemPrivilege(read: true, create: true, modify: true, delete: true),
            CreateAdmRolePrivilege(read: true, create: true, modify: true, delete: true),
            CreateAdmUserPrivilege(read: true, create: true, modify: true, delete: true)
        };

        // 2. Definición de Usuarios simulados (autenticación y matriz RBAC por perfil)
        _mockUsers = new List<MockUserRecord>
        {
            // Usuario jdoe: administrador de MICROID con CRUD completo en todos los módulos de Seguridad
            new(
                new User
                {
                    Username = "jdoe",
                    Name = "John Doe",
                    Avatar = null,
                    TypeAuthentication = "INTERNA",
                    AllowPasswordChange = true,
                    BaseRole = "Único",
                    Locked = UserLockStatus.None,
                    Privileges = BuildSecurityUserPrivileges(read: true, create: true, modify: true, delete: true)
                },
                "SecurePassword123!"
            ),
            // Usuario admin: administrador de MICROID con CRUD completo en todos los módulos de Seguridad
            new(
                new User
                {
                    Username = "admin",
                    Name = "Administrador Vogel",
                    Avatar = "images/avatars/admin.jpg",
                    TypeAuthentication = "INTERNA",
                    AllowPasswordChange = true,
                    BaseRole = "Único",
                    Locked = UserLockStatus.None,
                    Privileges = BuildSecurityUserPrivileges(read: true, create: true, modify: true, delete: true)
                },
                "Vogel2026*"
            ),
            // Usuario con autenticación externa y cambio de clave deshabilitado
            new(
                new User
                {
                    Username = "external_user",
                    Name = "Usuario Externo SSO",
                    Avatar = null,
                    TypeAuthentication = "EXTERNAL",
                    AllowPasswordChange = false,
                    BaseRole = "Único",
                    Locked = UserLockStatus.None,
                    Privileges = _mockPrivileges.Where(p => p.Id != 2014).Select(ClonePrivilege).ToList()
                },
                "External2026*"
            ),
            // Usuario RBAC de prueba: solo lectura sobre adm_priv, adm_system, adm_role y adm_user
            new(
                new User
                {
                    Username = "readonly_user",
                    Name = "Usuario Solo Lectura",
                    Avatar = null,
                    TypeAuthentication = "INTERNA",
                    AllowPasswordChange = true,
                    BaseRole = "Único",
                    Locked = UserLockStatus.None,
                    Privileges = BuildSecurityUserPrivileges(read: true, create: false, modify: false, delete: false)
                },
                "ReadOnly2026*"
            ),
            // Usuario RBAC de prueba: lectura e inactivación sobre adm_priv, adm_system, adm_role y adm_user
            new(
                new User
                {
                    Username = "read_delete_user",
                    Name = "Usuario Lectura e Inactivación",
                    Avatar = null,
                    TypeAuthentication = "INTERNA",
                    AllowPasswordChange = true,
                    BaseRole = "Único",
                    Locked = UserLockStatus.None,
                    Privileges = BuildSecurityUserPrivileges(read: true, create: false, modify: false, delete: true)
                },
                "ReadDelete2026*"
            ),
            // Usuario RBAC de prueba: solo creación (sin lectura) sobre adm_priv, adm_system, adm_role y adm_user
            new(
                new User
                {
                    Username = "create_only_user",
                    Name = "Usuario Solo Creación",
                    Avatar = null,
                    TypeAuthentication = "INTERNA",
                    AllowPasswordChange = true,
                    BaseRole = "Único",
                    Locked = UserLockStatus.None,
                    Privileges = BuildSecurityUserPrivileges(read: false, create: true, modify: false, delete: false)
                },
                "CreateOnly2026*"
            ),
            // Usuario de prueba para CA-01 / CA-02:
            // Posee explícitamente el privilegio /admsec/system con Read/Create/Modify/Delete = true,
            // pero NO tiene rol con is_admin = true en el sistema MICROID (IdSystem = 1).
            new(
                new User
                {
                    Username = "non_admin_sys_user",
                    Name = "Operador Sin Rol Admin MicroID",
                    Avatar = null,
                    TypeAuthentication = "INTERNA",
                    AllowPasswordChange = true,
                    BaseRole = "Único",
                    Locked = UserLockStatus.None,
                    Privileges = BuildSecurityUserPrivileges(read: true, create: true, modify: true, delete: true)
                },
                "NonAdminSys2026*"
            ),
            // Usuario de prueba en estado locked = 'P' (cambio obligatorio de contraseña inicial pendiente)
            new(
                new User
                {
                    Username = "pending_pw_user",
                    Name = "Usuario Cambio Clave Pendiente",
                    Avatar = null,
                    TypeAuthentication = "INTERNA",
                    AllowPasswordChange = true,
                    BaseRole = "Único",
                    Locked = UserLockStatus.PendingPasswordChange,
                    Privileges = _mockPrivileges.Select(ClonePrivilege).ToList()
                },
                "TempPass2026*"
            ),
            // Usuario de prueba en estado locked = 'S' (bloqueado por seguridad)
            new(
                new User
                {
                    Username = "locked_user",
                    Name = "Usuario Bloqueado Seguridad",
                    Avatar = null,
                    TypeAuthentication = "INTERNA",
                    AllowPasswordChange = true,
                    BaseRole = "Único",
                    Locked = UserLockStatus.Security,
                    Privileges = _mockPrivileges.Select(ClonePrivilege).ToList()
                },
                "Locked2026*"
            )
        };

        // 3. Catálogo semilla de Sistemas Soportados (supported_system)
        _mockSystems = new List<SystemAdminItemDto>
        {
            new()
            {
                IdSystem = MicroIdBaseSystemId,
                Alias = MicroIdBaseSystemAlias,
                Name = "MicroID Identity & Access Management",
                AuthOptions = new List<string> { "self", "LDAP", "OIDC" },
                AllowSelfRegistration = false,
                Status = "A",
                DateCreation = seedDate,
                UserCreation = "SYSTEM_SEED"
            },
            new()
            {
                IdSystem = 2,
                Alias = "VOGEL_PORTAL",
                Name = "Portal Corporativo Vogel",
                AuthOptions = new List<string> { "self", "OIDC" },
                AllowSelfRegistration = true,
                Status = "A",
                DateCreation = seedDate.AddDays(1),
                UserCreation = "admin"
            },
            new()
            {
                IdSystem = 3,
                Alias = "VOGEL_ERP",
                Name = "Sistema ERP Empresarial",
                AuthOptions = new List<string> { "LDAP" },
                AllowSelfRegistration = false,
                Status = "A",
                DateCreation = seedDate.AddDays(2),
                UserCreation = "admin"
            },
            new()
            {
                IdSystem = 4,
                Alias = "LEGACY_CRM",
                Name = "CRM Histórico Desincorporado",
                AuthOptions = new List<string> { "self" },
                AllowSelfRegistration = false,
                Status = "I",
                DateCreation = seedDate.AddDays(3),
                UserCreation = "admin",
                DateModification = seedDate.AddDays(10),
                UserModification = "admin"
            }
        };

        // 4. Catálogo semilla de Roles (role)
        _mockRoles = new List<RoleAdminItemDto>
        {
            new()
            {
                IdRole = 1,
                IdSystem = MicroIdBaseSystemId,
                Codename = "microid_admin",
                Name = "Administrador MicroID",
                Description = "Rol administrador global del sistema base MicroID",
                IsAdmin = true,
                Status = "A",
                DateCreation = seedDate,
                UserCreation = "SYSTEM_SEED"
            },
            new()
            {
                IdRole = 2,
                IdSystem = MicroIdBaseSystemId,
                Codename = "sec_operator",
                Name = "Operador de Seguridad",
                Description = "Gestión operativa de roles y usuarios sin administración de sistemas",
                IsAdmin = false,
                Status = "A",
                DateCreation = seedDate.AddDays(1),
                UserCreation = "admin"
            },
            new()
            {
                IdRole = 3,
                IdSystem = MicroIdBaseSystemId,
                Codename = "sec_auditor",
                Name = "Auditor de Seguridad",
                Description = "Consulta de catálogos de seguridad en modo solo lectura",
                IsAdmin = false,
                Status = "A",
                DateCreation = seedDate.AddDays(2),
                UserCreation = "admin"
            },
            new()
            {
                IdRole = 4,
                IdSystem = MicroIdBaseSystemId,
                Codename = "legacy_reviewer",
                Name = "Revisor Histórico",
                Description = "Rol inactivo para pruebas de reactivación",
                IsAdmin = false,
                Status = "I",
                DateCreation = seedDate.AddDays(3),
                UserCreation = "admin",
                DateModification = seedDate.AddDays(10),
                UserModification = "admin"
            },
            new()
            {
                IdRole = 5,
                IdSystem = 2,
                Codename = "portal_admin",
                Name = "Administrador Portal",
                Description = "Rol administrador exclusivo del Portal Corporativo",
                IsAdmin = true,
                Status = "A",
                DateCreation = seedDate.AddDays(4),
                UserCreation = "admin"
            }
        };

        // 5. Catálogo semilla de Usuarios Administrativos (app_user — sin contraseñas)
        _mockAdminUsers = new List<UserAdminItemDto>
        {
            new()
            {
                IdUser = 1,
                ExternalId = "kc-mock-0001",
                Username = "admin",
                Sysauth = "self",
                Mfa = "NO",
                Alias = "admin",
                FirstName = "Administrador",
                LastName = "Vogel",
                Email = "admin@vogel.local",
                Avatar = "images/avatars/admin.jpg",
                Status = "A",
                DateCreation = seedDate,
                UserCreation = "SYSTEM_SEED"
            },
            new()
            {
                IdUser = 2,
                ExternalId = "kc-mock-0002",
                Username = "jdoe",
                Sysauth = "self",
                Mfa = "NO",
                Alias = "jdoe",
                FirstName = "John",
                LastName = "Doe",
                Email = "jdoe@vogel.local",
                Avatar = null,
                Status = "A",
                DateCreation = seedDate,
                UserCreation = "SYSTEM_SEED"
            },
            new()
            {
                IdUser = 3,
                ExternalId = "kc-mock-0003",
                Username = "external_user",
                Sysauth = "OIDC",
                Mfa = "NO",
                Alias = "ext_sso",
                FirstName = "Usuario Externo",
                LastName = "SSO",
                Email = "external.sso@vogel.local",
                Avatar = null,
                Status = "A",
                DateCreation = seedDate.AddDays(1),
                UserCreation = "admin"
            },
            new()
            {
                IdUser = 4,
                ExternalId = "kc-mock-0004",
                Username = "readonly_user",
                Sysauth = "self",
                Mfa = "NO",
                Alias = "readonly",
                FirstName = "Usuario",
                LastName = "Solo Lectura",
                Email = "readonly@vogel.local",
                Avatar = null,
                Status = "A",
                DateCreation = seedDate.AddDays(1),
                UserCreation = "admin"
            },
            new()
            {
                IdUser = 5,
                ExternalId = "kc-mock-0005",
                Username = "read_delete_user",
                Sysauth = "self",
                Mfa = "TOTP",
                Alias = "readdel",
                FirstName = "Usuario",
                LastName = "Lectura e Inactivación",
                Email = "readdel@vogel.local",
                Avatar = null,
                Status = "A",
                DateCreation = seedDate.AddDays(1),
                UserCreation = "admin"
            },
            new()
            {
                IdUser = 6,
                ExternalId = "kc-mock-0006",
                Username = "create_only_user",
                Sysauth = "self",
                Mfa = "NO",
                Alias = "createonly",
                FirstName = "Usuario",
                LastName = "Solo Creación",
                Email = "createonly@vogel.local",
                Avatar = null,
                Status = "A",
                DateCreation = seedDate.AddDays(1),
                UserCreation = "admin"
            },
            new()
            {
                IdUser = 7,
                ExternalId = "kc-mock-0007",
                Username = "non_admin_sys_user",
                Sysauth = "self",
                Mfa = "NO",
                Alias = "nonadminsys",
                FirstName = "Operador",
                LastName = "Sin Rol Admin MicroID",
                Email = "nonadmin.sys@vogel.local",
                Avatar = null,
                Status = "A",
                DateCreation = seedDate.AddDays(2),
                UserCreation = "admin"
            },
            new()
            {
                IdUser = 8,
                ExternalId = "kc-mock-0008",
                Username = "inactive_user",
                Sysauth = "LDAP",
                Mfa = "EMAIL",
                Alias = "inactivo",
                FirstName = "Usuario",
                LastName = "Inactivo Demo",
                Email = "inactivo@vogel.local",
                Avatar = null,
                Status = "I",
                DateCreation = seedDate.AddDays(3),
                UserCreation = "admin",
                DateModification = seedDate.AddDays(10),
                UserModification = "admin"
            },
            new()
            {
                IdUser = 9,
                ExternalId = "kc-mock-0009",
                Username = "portal_only_user",
                Sysauth = "OIDC",
                Mfa = "NO",
                Alias = "portalonly",
                FirstName = "Usuario",
                LastName = "Portal Externo",
                Email = "portal.only@vogel.local",
                Avatar = null,
                Status = "A",
                DateCreation = seedDate.AddDays(4),
                UserCreation = "admin"
            }
        };

        // 6. Vinculaciones semilla usuario-sistema (user_system)
        _mockUserSystemLinks = new List<(int IdUser, int IdSystem)>
        {
            (1, MicroIdBaseSystemId),
            (2, MicroIdBaseSystemId),
            (3, MicroIdBaseSystemId),
            (4, MicroIdBaseSystemId),
            (5, MicroIdBaseSystemId),
            (6, MicroIdBaseSystemId),
            (7, MicroIdBaseSystemId),
            (7, 2),
            (8, MicroIdBaseSystemId),
            (9, 2)
        };

        // 7. Asignaciones semilla usuario-rol (user_role)
        // Nota: non_admin_sys_user (IdUser = 7) tiene sec_operator (IsAdmin = false en MICROID)
        // y portal_admin (IsAdmin = true en VOGEL_PORTAL, IdSystem = 2), pero NO tiene ningún rol
        // con IsAdmin = true en MICROID (IdSystem = 1).
        _mockUserRoleLinks = new List<(int IdUser, int IdRole)>
        {
            (1, 1), // admin -> microid_admin (IsAdmin = true en MICROID)
            (2, 1), // jdoe -> microid_admin (IsAdmin = true en MICROID)
            (3, 3), // external_user -> sec_auditor (IsAdmin = false en MICROID)
            (4, 1), // readonly_user -> microid_admin (IsAdmin = true en MICROID, para probar RBAC Read en system/role/user)
            (5, 1), // read_delete_user -> microid_admin (IsAdmin = true en MICROID, para probar RBAC Read+Delete)
            (6, 1), // create_only_user -> microid_admin (IsAdmin = true en MICROID, para probar RBAC Create-Only)
            (7, 2), // non_admin_sys_user -> sec_operator (IsAdmin = false en MICROID)
            (7, 5), // non_admin_sys_user -> portal_admin (IsAdmin = true en sistema 2, NO en MICROID)
            (9, 5)  // portal_only_user -> portal_admin (sistema 2)
        };

        // 8. Definición de Bloques de Trabajo (BlockWork)
        _mockBlockWorks = new List<BlockWork>
        {
            new BlockWork
            {
                Codename = "blockwork-demo",
                Title = "Gestión de Entidad Demo (Maestro-Detalle)",
                ShowInfo = true,
                KeyMasterAttribute = "Id",
                KeyDetailAttribute = "ItemCode",
                ActionSet = new ActionBlockWork
                {
                    Start = "work/blockwork-demo",
                    Capture = "api/blockwork-demo/capture",
                    Remove = "api/blockwork-demo/remove",
                    CancelMaster = "api/blockwork-demo/cancel-master",
                    ApplyMaster = "api/blockwork-demo/apply-master",
                    RevApplyMaster = "api/blockwork-demo/rev-apply-master",
                    ListDetailMaster = "api/blockwork-demo/list-detail-master",
                    DocMaster = "api/blockwork-demo/doc-master",
                    RepMaster = "api/blockwork-demo/rep-master",
                    Exit = "menu/sub_2_1"
                },
                ViewSet = new ViewBlockWork
                {
                    Info = "DemoInfoFrame",
                    Capture = "DemoCaptureFrame",
                    Filter = "DemoFilterFrame",
                    List = "DemoListFrame"
                }
            },
            new BlockWork
            {
                Codename = "op-secundaria",
                Title = "Operación Secundaria (BlockWork Autónomo)",
                ShowInfo = true,
                KeyMasterAttribute = "Id",
                KeyDetailAttribute = "ItemCode",
                ActionSet = new ActionBlockWork
                {
                    Start = "work/auto/op-secundaria",
                    Capture = "api/op-secundaria/capture",
                    Remove = "api/op-secundaria/remove",
                    CancelMaster = "api/op-secundaria/cancel-master",
                    ApplyMaster = "api/op-secundaria/apply-master",
                    RevApplyMaster = "api/op-secundaria/rev-apply-master",
                    ListDetailMaster = "api/op-secundaria/list-detail-master",
                    DocMaster = "api/op-secundaria/doc-master",
                    RepMaster = "api/op-secundaria/rep-master",
                    Exit = "menu/sub_2_1"
                },
                ViewSet = new ViewBlockWork
                {
                    Info = "OpSecundariaInfoFrame",
                    Capture = "OpSecundariaCaptureFrame",
                    Filter = "OpSecundariaFilterFrame",
                    List = "OpSecundariaListFrame"
                }
            }
        };

        // 9. Generación de registros detalle de prueba para la tabla paginada
        _mockDetailRecords = new List<Dictionary<string, object>>();
        for (int i = 1; i <= 35; i++)
        {
            _mockDetailRecords.Add(new Dictionary<string, object>
            {
                { "ItemCode", $"ITM-{i:D3}" },
                { "Description", $"Elemento de prueba número {i}" },
                { "Category", i % 2 == 0 ? "Categoría A" : "Categoría B" },
                { "Quantity", i * 5 },
                { "UnitPrice", 15.50m + (i * 1.25m) },
                { "Status", i % 3 == 0 ? "Inactivo" : "Activo" }
            });
        }
    }

    public Task<LoginResponseDto> AuthenticateAsync(LoginRequestDto request)
    {
        lock (_usersLock)
        {
            var found = _mockUsers.FirstOrDefault(u =>
                string.Equals(u.User.Username, request.Username, StringComparison.OrdinalIgnoreCase));

            if (found is null || !string.Equals(found.Password, request.Password, StringComparison.Ordinal))
            {
                return Task.FromResult(new LoginResponseDto
                {
                    Success = false,
                    Message = "Usuario o Clave incorrectos",
                    User = null
                });
            }

            if (found.User.IsSecurityLocked)
            {
                return Task.FromResult(new LoginResponseDto
                {
                    Success = false,
                    Message = SecurityLockedMessage,
                    User = null
                });
            }

            var clonedUser = CloneUser(found.User);
            if (clonedUser.IsPendingPasswordChange)
            {
                // Fail-closed: sesión restringida únicamente para cambio obligatorio de contraseña.
                clonedUser.Privileges = new List<Privilege>();
                clonedUser.IsMicroIdSystemAdmin = false;
                clonedUser.IsSystemAdmin = false;
                clonedUser.AllowPasswordChange = true;
                clonedUser.TypeAuthentication = "INTERNA";
            }

            return Task.FromResult(new LoginResponseDto
            {
                Success = true,
                Message = "Autenticación exitosa",
                User = clonedUser
            });
        }
    }

    public Task<User?> GetUserByUsernameAsync(string username)
    {
        lock (_usersLock)
        {
            var user = _mockUsers.FirstOrDefault(u =>
                string.Equals(u.User.Username, username, StringComparison.OrdinalIgnoreCase))?.User;

            return Task.FromResult(user is null ? null : CloneUser(user));
        }
    }

    public Task<MockChangePasswordResult> ChangePasswordAsync(
        string username,
        string currentPassword,
        string newPassword)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return Task.FromResult(new MockChangePasswordResult(
                false,
                401,
                "Sesión no válida o usuario no encontrado."));
        }

        if (string.IsNullOrWhiteSpace(currentPassword) || string.IsNullOrWhiteSpace(newPassword))
        {
            return Task.FromResult(new MockChangePasswordResult(
                false,
                400,
                "Debe proporcionar la contraseña actual y la nueva contraseña."));
        }

        lock (_usersLock)
        {
            var record = _mockUsers.FirstOrDefault(u =>
                string.Equals(u.User.Username, username.Trim(), StringComparison.OrdinalIgnoreCase));

            if (record is null)
            {
                return Task.FromResult(new MockChangePasswordResult(
                    false,
                    401,
                    "Sesión no válida o usuario no encontrado."));
            }

            var normalizedLock = UserLockStatus.Normalize(record.User.Locked);

            if (record.User.IsSecurityLocked)
            {
                return Task.FromResult(new MockChangePasswordResult(
                    false,
                    403,
                    SecurityLockedMessage,
                    UserLockStatus.Security));
            }

            if (!record.User.AllowPasswordChange)
            {
                return Task.FromResult(new MockChangePasswordResult(
                    false,
                    400,
                    "El usuario no tiene habilitado el cambio de contraseña local.",
                    normalizedLock));
            }

            if (!string.Equals(record.Password, currentPassword, StringComparison.Ordinal))
            {
                return Task.FromResult(new MockChangePasswordResult(
                    false,
                    401,
                    "La contraseña actual es incorrecta.",
                    normalizedLock));
            }

            if (newPassword.Length < 8)
            {
                return Task.FromResult(new MockChangePasswordResult(
                    false,
                    400,
                    "La nueva contraseña debe tener al menos 8 caracteres.",
                    normalizedLock));
            }

            record.Password = newPassword;
            if (record.User.IsPendingPasswordChange)
            {
                record.User.Locked = UserLockStatus.None;
            }

            return Task.FromResult(new MockChangePasswordResult(
                true,
                200,
                "Contraseña actualizada exitosamente.",
                UserLockStatus.Normalize(record.User.Locked)));
        }
    }

    public Task<List<Privilege>> GetRootPrivilegesAsync()
    {
        var roots = _mockPrivileges.Where(p => p.IdParent == 0)
                                   .OrderBy(p => p.Order)
                                   .Select(ClonePrivilege)
                                   .ToList();

        return Task.FromResult(roots);
    }

    public Task<List<Privilege>> GetSubPrivilegesAsync(int parentId)
    {
        var subs = _mockPrivileges.Where(p => p.IdParent == parentId)
                                  .OrderBy(p => p.Group)
                                  .ThenBy(p => p.Order)
                                  .Select(ClonePrivilege)
                                  .ToList();

        return Task.FromResult(subs);
    }

    public Task<Privilege?> GetPrivilegeByIdAsync(int id)
    {
        var privilege = _mockPrivileges.FirstOrDefault(p => p.Id == id)
            ?? _defaultSecurityPrivileges.FirstOrDefault(p => p.Id == id);

        return Task.FromResult(privilege is null ? null : ClonePrivilege(privilege));
    }

    public Task<Privilege?> GetPrivilegeByCodenameAsync(string codename)
    {
        var privilege = _mockPrivileges.FirstOrDefault(p =>
                string.Equals(p.Codename, codename, StringComparison.OrdinalIgnoreCase))
            ?? _defaultSecurityPrivileges.FirstOrDefault(p =>
                string.Equals(p.Codename, codename, StringComparison.OrdinalIgnoreCase));

        return Task.FromResult(privilege is null ? null : ClonePrivilege(privilege));
    }

    public Task<BlockWork?> GetBlockWorkAsync(string codename)
    {
        var bw = _mockBlockWorks.FirstOrDefault(b =>
            string.Equals(b.Codename, codename, StringComparison.OrdinalIgnoreCase));

        return Task.FromResult(bw);
    }

    public Task<(List<Dictionary<string, object>> Items, int TotalCount)> GetDetailDataPagedAsync(
        string blockWorkCodename, int pageNumber, int pageSize)
    {
        if (pageNumber < 1) pageNumber = 1;
        if (pageSize < 1) pageSize = 10;

        var total = _mockDetailRecords.Count;
        var pagedItems = _mockDetailRecords
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return Task.FromResult((pagedItems, total));
    }

    public Task<List<SystemAdminItemDto>> GetSupportedSystemsAsync()
    {
        var systems = _mockSystems.Select(s => new SystemAdminItemDto
        {
            IdSystem = s.IdSystem,
            Alias = s.Alias,
            Name = s.Name,
            AuthOptions = new List<string>(s.AuthOptions),
            AllowSelfRegistration = s.AllowSelfRegistration,
            Status = s.Status,
            DateCreation = s.DateCreation,
            UserCreation = s.UserCreation,
            DateModification = s.DateModification,
            UserModification = s.UserModification
        }).ToList();

        return Task.FromResult(systems);
    }

    public Task<List<RoleAdminItemDto>> GetRolesAsync()
    {
        var roles = _mockRoles.Select(r => new RoleAdminItemDto
        {
            IdRole = r.IdRole,
            IdSystem = r.IdSystem,
            Codename = r.Codename,
            Name = r.Name,
            Description = r.Description,
            IsAdmin = r.IsAdmin,
            Status = r.Status,
            DateCreation = r.DateCreation,
            UserCreation = r.UserCreation,
            DateModification = r.DateModification,
            UserModification = r.UserModification
        }).ToList();

        return Task.FromResult(roles);
    }

    public Task<List<UserAdminItemDto>> GetAdminUsersAsync()
    {
        var users = _mockAdminUsers.Select(u => new UserAdminItemDto
        {
            IdUser = u.IdUser,
            ExternalId = u.ExternalId,
            Username = u.Username,
            Sysauth = u.Sysauth,
            Mfa = u.Mfa,
            Alias = u.Alias,
            FirstName = u.FirstName,
            LastName = u.LastName,
            Email = u.Email,
            Avatar = u.Avatar,
            Status = u.Status,
            DateCreation = u.DateCreation,
            UserCreation = u.UserCreation,
            DateModification = u.DateModification,
            UserModification = u.UserModification
        }).ToList();

        return Task.FromResult(users);
    }

    public Task<List<(int IdUser, int IdSystem)>> GetUserSystemLinksAsync()
        => Task.FromResult(new List<(int IdUser, int IdSystem)>(_mockUserSystemLinks));

    public Task<List<(int IdUser, int IdRole)>> GetUserRoleLinksAsync()
        => Task.FromResult(new List<(int IdUser, int IdRole)>(_mockUserRoleLinks));

    public Task<bool> HasActiveMicroIdAdminRoleAsync(string username)
    {
        var microIdSystem = _mockSystems.FirstOrDefault(s =>
            s.IdSystem == MicroIdBaseSystemId &&
            string.Equals(s.Alias, MicroIdBaseSystemAlias, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(s.Status, "A", StringComparison.OrdinalIgnoreCase));

        if (microIdSystem is null)
        {
            return Task.FromResult(false);
        }

        return HasActiveSystemAdminRoleAsync(username, microIdSystem.IdSystem);
    }

    public Task<bool> HasActiveSystemAdminRoleAsync(string username, int idSystem)
    {
        if (string.IsNullOrWhiteSpace(username) || idSystem <= 0)
        {
            return Task.FromResult(false);
        }

        var normalizedUsername = username.Trim();

        var targetSystem = _mockSystems.FirstOrDefault(s =>
            s.IdSystem == idSystem &&
            string.Equals(s.Status, "A", StringComparison.OrdinalIgnoreCase));

        if (targetSystem is null)
        {
            return Task.FromResult(false);
        }

        var adminUser = _mockAdminUsers.FirstOrDefault(u =>
            string.Equals(u.Username, normalizedUsername, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(u.Status, "A", StringComparison.OrdinalIgnoreCase));

        if (adminUser is null)
        {
            return Task.FromResult(false);
        }

        var isLinkedToSystem = _mockUserSystemLinks.Any(link =>
            link.IdUser == adminUser.IdUser &&
            link.IdSystem == targetSystem.IdSystem);

        if (!isLinkedToSystem)
        {
            return Task.FromResult(false);
        }

        var assignedRoleIds = _mockUserRoleLinks
            .Where(ur => ur.IdUser == adminUser.IdUser)
            .Select(ur => ur.IdRole)
            .ToHashSet();

        var hasActiveAdminRoleInSystem = _mockRoles.Any(r =>
            assignedRoleIds.Contains(r.IdRole) &&
            r.IdSystem == targetSystem.IdSystem &&
            r.IsAdmin &&
            string.Equals(r.Status, "A", StringComparison.OrdinalIgnoreCase));

        return Task.FromResult(hasActiveAdminRoleInSystem);
    }

    private List<Privilege> BuildSecurityUserPrivileges(bool read, bool create, bool modify, bool delete)
    {
        var privileges = _mockPrivileges.Select(ClonePrivilege).ToList();
        privileges.Add(CreateAdmSecurityMenuPrivilege());
        privileges.Add(CreateAdmPrivPrivilege(read, create, modify, delete));
        privileges.Add(CreateAdmSystemPrivilege(read, create, modify, delete));
        privileges.Add(CreateAdmRolePrivilege(read, create, modify, delete));
        privileges.Add(CreateAdmUserPrivilege(read, create, modify, delete));

        return privileges;
    }

    private static Privilege CreateAdmSecurityMenuPrivilege() => new()
    {
        Id = 3,
        IdParent = 1,
        Codename = "adm_sec",
        Group = "Seguridad",
        Title = "Seguridad",
        Action = "/admsec/menu",
        Icon = "icons/roles.svg",
        Order = 4,
        Access = new PrivilegeAccess
        {
            Read = true,
            Execute = true
        }
    };

    private static Privilege CreateAdmPrivPrivilege(bool read, bool create, bool modify, bool delete) => new()
    {
        Id = 204,
        IdParent = 3,
        Codename = "adm_priv",
        Group = "Seguridad",
        Title = "Administración de Privilegios",
        Action = "/admsec/priv",
        Icon = "icons/roles.svg",
        Order = 1,
        Access = BuildCrudAccess(read, create, modify, delete)
    };

    private static Privilege CreateAdmSystemPrivilege(bool read, bool create, bool modify, bool delete) => new()
    {
        Id = 205,
        IdParent = 3,
        Codename = "adm_system",
        Group = "Seguridad",
        Title = "Administración de Sistemas",
        Action = "/admsec/system",
        Icon = "icons/roles.svg",
        Order = 2,
        Access = BuildCrudAccess(read, create, modify, delete)
    };

    private static Privilege CreateAdmRolePrivilege(bool read, bool create, bool modify, bool delete) => new()
    {
        Id = 206,
        IdParent = 3,
        Codename = "adm_role",
        Group = "Seguridad",
        Title = "Administración de Roles",
        Action = "/admsec/role",
        Icon = "icons/roles.svg",
        Order = 3,
        Access = BuildCrudAccess(read, create, modify, delete)
    };

    private static Privilege CreateAdmUserPrivilege(bool read, bool create, bool modify, bool delete) => new()
    {
        Id = 207,
        IdParent = 3,
        Codename = "adm_user",
        Group = "Seguridad",
        Title = "Administración de Usuarios",
        Action = "/admsec/user",
        Icon = "icons/users.svg",
        Order = 4,
        Access = BuildCrudAccess(read, create, modify, delete)
    };

    private static PrivilegeAccess BuildCrudAccess(bool read, bool create, bool modify, bool delete) => new()
    {
        Read = read,
        Create = create,
        Modify = modify,
        Delete = delete,
        Execute = read || create || modify || delete
    };

    private static User CloneUser(User source) => new()
    {
        Username = source.Username,
        Name = source.Name,
        Avatar = source.Avatar,
        TypeAuthentication = source.TypeAuthentication,
        AllowPasswordChange = source.AllowPasswordChange,
        BaseRole = source.BaseRole,
        IsMicroIdSystemAdmin = source.IsMicroIdSystemAdmin,
        IsSystemAdmin = source.IsSystemAdmin,
        Locked = UserLockStatus.Normalize(source.Locked),
        Privileges = source.Privileges?.Select(ClonePrivilege).ToList() ?? new List<Privilege>()
    };

    private static Privilege ClonePrivilege(Privilege source) => new()
    {
        Id = source.Id,
        IdParent = source.IdParent,
        Codename = source.Codename,
        Group = source.Group,
        Title = source.Title,
        Action = source.Action,
        Icon = source.Icon,
        Order = source.Order,
        Access = source.Access is null
            ? null
            : new PrivilegeAccess
            {
                Read = source.Access.Read,
                Create = source.Access.Create,
                Modify = source.Access.Modify,
                Delete = source.Access.Delete,
                Validate = source.Access.Validate,
                Execute = source.Access.Execute,
                Approve = source.Access.Approve
            }
    };
}
