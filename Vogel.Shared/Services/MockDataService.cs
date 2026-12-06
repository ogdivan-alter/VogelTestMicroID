using System.ComponentModel.DataAnnotations;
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

    private sealed class MockRolePrivilegeRecord(int idRole, int idPrivilege, PrivilegeAccessDto access)
    {
        public int IdRole { get; } = idRole;
        public int IdPrivilege { get; } = idPrivilege;
        public PrivilegeAccessDto Access { get; set; } = access.Copy();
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
    private readonly List<PrivilegeAdminItemDto> _mockAdminPrivileges;
    private readonly List<MockRolePrivilegeRecord> _mockRolePrivilegeLinks;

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
            },
            new()
            {
                IdRole = 6,
                IdSystem = 2,
                Codename = "portal_editor",
                Name = "Editor Portal",
                Description = "Rol operativo de edición de contenidos en el Portal Corporativo",
                IsAdmin = false,
                Status = "A",
                DateCreation = seedDate.AddDays(5),
                UserCreation = "admin"
            },
            new()
            {
                IdRole = 7,
                IdSystem = 3,
                Codename = "erp_admin",
                Name = "Administrador ERP",
                Description = "Rol administrador del Sistema ERP Empresarial (requiere LDAP)",
                IsAdmin = true,
                Status = "A",
                DateCreation = seedDate.AddDays(6),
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

        // 7b. Catálogo administrativo semilla de Privilegios (privilege) por sistema
        // Incluye privilegios DEMO + Seguridad en MICROID (IdSystem = 1), un privilegio inactivo (299)
        // y un privilegio activo huérfano (300 cuyo IdParent = 299 está inactivo), más catálogos de sistemas 2 y 3.
        _mockAdminPrivileges = BuildSeedAdminPrivileges();

        // 7c. Asignaciones semilla rol-privilegio (role_privilege) con matriz PrivilegeAccessDto
        _mockRolePrivilegeLinks = BuildSeedRolePrivilegeLinks();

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
        lock (_usersLock)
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
    }

    public Task<List<RoleAdminItemDto>> GetRolesAsync()
    {
        lock (_usersLock)
        {
            var roles = _mockRoles.Select(CloneRoleItem).ToList();
            return Task.FromResult(roles);
        }
    }

    public Task<List<UserAdminItemDto>> GetAdminUsersAsync()
    {
        lock (_usersLock)
        {
            var users = _mockAdminUsers.Select(CloneAdminUserItem).ToList();
            return Task.FromResult(users);
        }
    }

    public Task<List<(int IdUser, int IdSystem)>> GetUserSystemLinksAsync()
    {
        lock (_usersLock)
        {
            return Task.FromResult(new List<(int IdUser, int IdSystem)>(_mockUserSystemLinks));
        }
    }

    public Task<List<(int IdUser, int IdRole)>> GetUserRoleLinksAsync()
    {
        lock (_usersLock)
        {
            return Task.FromResult(new List<(int IdUser, int IdRole)>(_mockUserRoleLinks));
        }
    }

    public Task<bool> HasActiveMicroIdAdminRoleAsync(string username)
    {
        lock (_usersLock)
        {
            var microIdSystem = _mockSystems.FirstOrDefault(s =>
                s.IdSystem == MicroIdBaseSystemId &&
                string.Equals(s.Alias, MicroIdBaseSystemAlias, StringComparison.OrdinalIgnoreCase) &&
                IsActiveStatus(s.Status));

            if (microIdSystem is null)
            {
                return Task.FromResult(false);
            }

            return HasActiveSystemAdminRoleAsync(username, microIdSystem.IdSystem);
        }
    }

    public Task<bool> HasActiveSystemAdminRoleAsync(string username, int idSystem)
    {
        if (string.IsNullOrWhiteSpace(username) || idSystem <= 0)
        {
            return Task.FromResult(false);
        }

        var normalizedUsername = username.Trim();

        lock (_usersLock)
        {
            var targetSystem = _mockSystems.FirstOrDefault(s =>
                s.IdSystem == idSystem &&
                IsActiveStatus(s.Status));

            if (targetSystem is null)
            {
                return Task.FromResult(false);
            }

            var adminUser = _mockAdminUsers.FirstOrDefault(u =>
                string.Equals(u.Username, normalizedUsername, StringComparison.OrdinalIgnoreCase) &&
                IsActiveStatus(u.Status));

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
                IsActiveStatus(r.Status));

            return Task.FromResult(hasActiveAdminRoleInSystem);
        }
    }

    public Task<List<PrivilegeAdminItemDto>> GetAdminPrivilegesAsync(int? idSystem = null)
    {
        lock (_usersLock)
        {
            IEnumerable<PrivilegeAdminItemDto> query = _mockAdminPrivileges;
            if (idSystem.HasValue)
            {
                query = query.Where(p => p.IdSystem == idSystem.Value);
            }

            var list = query
                .OrderBy(p => p.IdSystem)
                .ThenBy(p => p.IdPrivilege)
                .Select(CloneAdminPrivilegeItem)
                .ToList();

            return Task.FromResult(list);
        }
    }

    public Task<List<(int IdRole, int IdPrivilege, PrivilegeAccessDto Access)>> GetRolePrivilegeLinksAsync(int? idRole = null)
    {
        lock (_usersLock)
        {
            IEnumerable<MockRolePrivilegeRecord> query = _mockRolePrivilegeLinks;
            if (idRole.HasValue)
            {
                query = query.Where(rp => rp.IdRole == idRole.Value);
            }

            var list = query
                .Select(rp => (rp.IdRole, rp.IdPrivilege, rp.Access.Copy()))
                .ToList();

            return Task.FromResult(list);
        }
    }

    public Task<MockDataOperationResult<List<UserRoleAssignmentItemDto>>> GetAssignableRolesAsync(int idSystem)
    {
        if (idSystem <= 0)
        {
            return Task.FromResult(MockDataOperationResult<List<UserRoleAssignmentItemDto>>.Fail(
                400,
                "El identificador del sistema debe ser mayor a 0."));
        }

        lock (_usersLock)
        {
            var system = _mockSystems.FirstOrDefault(s => s.IdSystem == idSystem);
            if (system is null || !IsActiveStatus(system.Status))
            {
                return Task.FromResult(MockDataOperationResult<List<UserRoleAssignmentItemDto>>.Fail(
                    422,
                    "El sistema seleccionado no existe o se encuentra inactivo."));
            }

            var roles = _mockRoles
                .Where(r => r.IdSystem == idSystem && IsActiveStatus(r.Status))
                .OrderBy(r => r.Codename, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(MapToRoleAssignmentItem)
                .ToList();

            return Task.FromResult(MockDataOperationResult<List<UserRoleAssignmentItemDto>>.Ok(roles));
        }
    }

    public Task<MockDataOperationResult<UserRolesResponseDto>> GetUserRolesAsync(int idUser, int idSystem)
    {
        if (idUser <= 0)
        {
            return Task.FromResult(MockDataOperationResult<UserRolesResponseDto>.Fail(
                400,
                "El identificador del usuario debe ser mayor a 0."));
        }

        if (idSystem <= 0)
        {
            return Task.FromResult(MockDataOperationResult<UserRolesResponseDto>.Fail(
                400,
                "El identificador del sistema debe ser mayor a 0."));
        }

        lock (_usersLock)
        {
            var system = _mockSystems.FirstOrDefault(s => s.IdSystem == idSystem);
            if (system is null || !IsActiveStatus(system.Status))
            {
                return Task.FromResult(MockDataOperationResult<UserRolesResponseDto>.Fail(
                    422,
                    "El sistema seleccionado no existe o se encuentra inactivo."));
            }

            var user = _mockAdminUsers.FirstOrDefault(u => u.IdUser == idUser);
            if (user is null)
            {
                return Task.FromResult(MockDataOperationResult<UserRolesResponseDto>.Fail(
                    404,
                    "El usuario solicitado no existe."));
            }

            if (!IsActiveStatus(user.Status))
            {
                return Task.FromResult(MockDataOperationResult<UserRolesResponseDto>.Fail(
                    422,
                    "El usuario solicitado se encuentra inactivo."));
            }

            var snapshot = BuildUserRolesSnapshotUnsafe(idUser, idSystem);
            return Task.FromResult(MockDataOperationResult<UserRolesResponseDto>.Ok(snapshot));
        }
    }

    public Task<MockDataOperationResult<SyncUserRolesResponseDto>> SyncUserRolesAsync(
        int idUser,
        int idSystem,
        SyncUserRolesRequestDto request)
    {
        if (idUser <= 0)
        {
            return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                400,
                "El identificador del usuario debe ser mayor a 0."));
        }

        if (idSystem <= 0)
        {
            return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                400,
                "El identificador del sistema debe ser mayor a 0."));
        }

        var dtoError = TryValidateObject(request, "La solicitud de sincronización de roles es obligatoria.");
        if (dtoError is not null)
        {
            return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(400, dtoError));
        }

        var associateIds = (request.AssociateRoleIds ?? new List<int>()).Distinct().ToList();
        var disassociateIds = (request.DisassociateRoleIds ?? new List<int>()).Distinct().ToList();

        lock (_usersLock)
        {
            var system = _mockSystems.FirstOrDefault(s => s.IdSystem == idSystem);
            if (system is null || !IsActiveStatus(system.Status))
            {
                return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                    422,
                    "El sistema seleccionado no existe o se encuentra inactivo."));
            }

            var user = _mockAdminUsers.FirstOrDefault(u => u.IdUser == idUser);
            if (user is null)
            {
                return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                    404,
                    "El usuario solicitado no existe."));
            }

            if (!IsActiveStatus(user.Status))
            {
                return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                    422,
                    "El usuario solicitado se encuentra inactivo."));
            }

            var isAlreadyLinkedToSystem = _mockUserSystemLinks.Any(us =>
                us.IdUser == idUser && us.IdSystem == idSystem);

            var existingAssignedRoleIds = _mockUserRoleLinks
                .Where(ur => ur.IdUser == idUser)
                .Select(ur => ur.IdRole)
                .ToHashSet();

            var rolesToAdd = new List<int>();
            if (associateIds.Count > 0)
            {
                if (!isAlreadyLinkedToSystem)
                {
                    var isCompatibleSysauth = system.AuthOptions.Any(opt =>
                        string.Equals(opt, user.Sysauth, StringComparison.OrdinalIgnoreCase));

                    if (!isCompatibleSysauth)
                    {
                        return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                            422,
                            $"El método de autenticación del usuario ('{user.Sysauth}') no es compatible con las opciones soportadas por el sistema '{system.Alias}'. Opciones soportadas: [{string.Join(", ", system.AuthOptions)}]."));
                    }
                }

                foreach (var roleId in associateIds)
                {
                    var role = _mockRoles.FirstOrDefault(r => r.IdRole == roleId);
                    if (role is null)
                    {
                        return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                            422,
                            $"El rol con ID {roleId} no existe en el sistema."));
                    }

                    if (role.IdSystem != idSystem)
                    {
                        return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                            422,
                            $"El rol '{role.Codename}' no pertenece al sistema seleccionado."));
                    }

                    if (!IsActiveStatus(role.Status))
                    {
                        return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                            422,
                            $"El rol '{role.Codename}' se encuentra inactivo."));
                    }

                    if (!existingAssignedRoleIds.Contains(roleId))
                    {
                        rolesToAdd.Add(roleId);
                    }
                }

                if (rolesToAdd.Count == 0 && disassociateIds.Count == 0)
                {
                    return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                        422,
                        "La lista efectiva de roles a asignar quedó vacía tras omitir roles previamente asignados."));
                }
            }

            if (disassociateIds.Count > 0)
            {
                if (!isAlreadyLinkedToSystem && associateIds.Count == 0)
                {
                    return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                        422,
                        "El usuario no se encuentra asociado al sistema seleccionado."));
                }

                foreach (var roleId in disassociateIds)
                {
                    var role = _mockRoles.FirstOrDefault(r => r.IdRole == roleId);
                    if (role is null)
                    {
                        return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                            422,
                            $"El rol con ID {roleId} no existe en el sistema."));
                    }

                    if (role.IdSystem != idSystem)
                    {
                        return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                            422,
                            $"El rol '{role.Codename}' no pertenece al sistema seleccionado."));
                    }

                    if (!IsActiveStatus(role.Status))
                    {
                        return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                            422,
                            $"El rol '{role.Codename}' se encuentra inactivo."));
                    }

                    if (!existingAssignedRoleIds.Contains(roleId))
                    {
                        return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Fail(
                            422,
                            $"El rol '{role.Codename}' no está asignado actualmente al usuario."));
                    }
                }
            }

            // Mutación atómica tras superar todas las validaciones
            if (associateIds.Count > 0 && !isAlreadyLinkedToSystem)
            {
                _mockUserSystemLinks.Add((idUser, idSystem));
            }

            var addedCount = 0;
            foreach (var roleId in rolesToAdd)
            {
                _mockUserRoleLinks.Add((idUser, roleId));
                addedCount++;
            }

            var removedCount = 0;
            foreach (var roleId in disassociateIds)
            {
                removedCount += _mockUserRoleLinks.RemoveAll(ur => ur.IdUser == idUser && ur.IdRole == roleId);
            }

            var snapshot = BuildUserRolesSnapshotUnsafe(idUser, idSystem);
            var response = new SyncUserRolesResponseDto
            {
                IdUser = idUser,
                IdSystem = idSystem,
                Assigned = snapshot.Assigned,
                Available = snapshot.Available,
                AddedCount = addedCount,
                RemovedCount = removedCount
            };

            return Task.FromResult(MockDataOperationResult<SyncUserRolesResponseDto>.Ok(response));
        }
    }

    public Task<MockDataOperationResult<RolePrivilegesTreeResponseDto>> GetRolePrivilegesTreeAsync(
        int idRole,
        int? expectedIdSystem = null)
    {
        if (idRole <= 0)
        {
            return Task.FromResult(MockDataOperationResult<RolePrivilegesTreeResponseDto>.Fail(
                400,
                "El identificador del rol debe ser mayor a 0."));
        }

        if (expectedIdSystem.HasValue && expectedIdSystem.Value <= 0)
        {
            return Task.FromResult(MockDataOperationResult<RolePrivilegesTreeResponseDto>.Fail(
                400,
                "El identificador del sistema debe ser mayor a 0."));
        }

        lock (_usersLock)
        {
            var role = _mockRoles.FirstOrDefault(r => r.IdRole == idRole);
            if (role is null ||
                (expectedIdSystem.HasValue && role.IdSystem != expectedIdSystem.Value) ||
                !IsActiveStatus(role.Status))
            {
                return Task.FromResult(MockDataOperationResult<RolePrivilegesTreeResponseDto>.Fail(
                    404,
                    "El rol solicitado no existe o se encuentra inactivo."));
            }

            var system = _mockSystems.FirstOrDefault(s => s.IdSystem == role.IdSystem);
            if (system is null || !IsActiveStatus(system.Status))
            {
                return Task.FromResult(MockDataOperationResult<RolePrivilegesTreeResponseDto>.Fail(
                    422,
                    "El sistema asociado al rol no existe o se encuentra inactivo."));
            }

            var items = BuildRolePrivilegeNodesUnsafe(role.IdRole, role.IdSystem);
            var response = new RolePrivilegesTreeResponseDto
            {
                IdRole = role.IdRole,
                IdSystem = role.IdSystem,
                Items = items
            };

            return Task.FromResult(MockDataOperationResult<RolePrivilegesTreeResponseDto>.Ok(response));
        }
    }

    public Task<MockDataOperationResult<SyncRolePrivilegesResponseDto>> SyncRolePrivilegesAsync(
        int idRole,
        SyncRolePrivilegesRequestDto request,
        int? expectedIdSystem = null)
    {
        if (idRole <= 0)
        {
            return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(
                400,
                "El identificador del rol debe ser mayor a 0."));
        }

        if (expectedIdSystem.HasValue && expectedIdSystem.Value <= 0)
        {
            return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(
                400,
                "El identificador del sistema debe ser mayor a 0."));
        }

        var dtoError = TryValidateObject(request, "La solicitud de sincronización de privilegios del rol es obligatoria.");
        if (dtoError is not null)
        {
            return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(400, dtoError));
        }

        var addList = request.AddPrivileges ?? new List<RolePrivilegeMutationItemDto>();
        var updateList = request.UpdatePrivileges ?? new List<RolePrivilegeMutationItemDto>();
        var removeList = request.RemovePrivilegeIds ?? new List<int>();
        var reparentList = request.ReparentChanges ?? new List<PrivilegeReparentItemDto>();
        var sortOrderList = request.SortOrderChanges ?? new List<PrivilegeSortOrderItemDto>();

        lock (_usersLock)
        {
            var role = _mockRoles.FirstOrDefault(r => r.IdRole == idRole);
            if (role is null)
            {
                return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(
                    422,
                    "El rol solicitado no existe o se encuentra inactivo."));
            }

            if (expectedIdSystem.HasValue && role.IdSystem != expectedIdSystem.Value)
            {
                return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(
                    404,
                    "El rol solicitado no existe o no pertenece al sistema seleccionado."));
            }

            if (!IsActiveStatus(role.Status))
            {
                return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(
                    422,
                    "El rol solicitado se encuentra inactivo."));
            }

            var system = _mockSystems.FirstOrDefault(s => s.IdSystem == role.IdSystem);
            if (system is null || !IsActiveStatus(system.Status))
            {
                return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(
                    422,
                    "El sistema asociado al rol no existe o se encuentra inactivo."));
            }

            // 1. Validar ReparentChanges (incluyendo existencia, activo, mismo idSystem, no auto-referencia y cero ciclos)
            if (reparentList.Count > 0)
            {
                var reparentError = ValidateAndApplyReparentChangesUnsafe(role.IdSystem, reparentList, applyChanges: false);
                if (reparentError is not null)
                {
                    return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(
                        reparentError.Value.StatusCode,
                        reparentError.Value.Message));
                }
            }

            var privilegesById = _mockAdminPrivileges.ToDictionary(p => p.IdPrivilege);
            var existingRolePrivileges = _mockRolePrivilegeLinks
                .Where(rp => rp.IdRole == role.IdRole)
                .ToDictionary(rp => rp.IdPrivilege);

            // 1.b Validar SortOrderChanges (existencia, activo, mismo idSystem y sort_order >= 0)
            foreach (var sortChange in sortOrderList)
            {
                var privError = ValidateActiveSystemPrivilegeUnsafe(privilegesById, sortChange.IdPrivilege, role.IdSystem);
                if (privError is not null)
                {
                    return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(422, privError));
                }

                if (sortChange.NewSortOrder < 0)
                {
                    return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(
                        400,
                        "El orden del privilegio debe ser mayor o igual a 0."));
                }
            }

            // 2. Validar bajas (RemovePrivilegeIds)
            foreach (var removeId in removeList)
            {
                var privError = ValidateActiveSystemPrivilegeUnsafe(privilegesById, removeId, role.IdSystem);
                if (privError is not null)
                {
                    return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(422, privError));
                }

                if (!existingRolePrivileges.ContainsKey(removeId))
                {
                    return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(
                        422,
                        $"El privilegio con ID {removeId} no se encuentra asignado actualmente al rol."));
                }
            }

            // 3. Validar altas (AddPrivileges)
            foreach (var addItem in addList)
            {
                var privError = ValidateActiveSystemPrivilegeUnsafe(privilegesById, addItem.IdPrivilege, role.IdSystem);
                if (privError is not null)
                {
                    return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(422, privError));
                }
            }

            // 4. Validar modificaciones (UpdatePrivileges)
            foreach (var updateItem in updateList)
            {
                var privError = ValidateActiveSystemPrivilegeUnsafe(privilegesById, updateItem.IdPrivilege, role.IdSystem);
                if (privError is not null)
                {
                    return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(422, privError));
                }

                if (!existingRolePrivileges.ContainsKey(updateItem.IdPrivilege))
                {
                    return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Fail(
                        422,
                        $"El privilegio con ID {updateItem.IdPrivilege} no se encuentra asignado actualmente al rol."));
                }
            }

            // 5. Aplicar todas las mutaciones de forma atómica tras validar todo el lote
            var reparentedCount = 0;
            if (reparentList.Count > 0)
            {
                ValidateAndApplyReparentChangesUnsafe(role.IdSystem, reparentList, applyChanges: true);
                reparentedCount = reparentList.Count;
            }

            var reorderedCount = 0;
            foreach (var sortChange in sortOrderList)
            {
                if (privilegesById.TryGetValue(sortChange.IdPrivilege, out var priv))
                {
                    priv.SortOrder = sortChange.NewSortOrder;
                    reorderedCount++;
                }
            }

            var removedCount = 0;
            foreach (var removeId in removeList)
            {
                removedCount += _mockRolePrivilegeLinks.RemoveAll(rp =>
                    rp.IdRole == role.IdRole && rp.IdPrivilege == removeId);
                existingRolePrivileges.Remove(removeId);
            }

            var addedCount = 0;
            foreach (var addItem in addList)
            {
                if (existingRolePrivileges.TryGetValue(addItem.IdPrivilege, out var existing))
                {
                    existing.Access = addItem.Access.Copy();
                }
                else
                {
                    var created = new MockRolePrivilegeRecord(role.IdRole, addItem.IdPrivilege, addItem.Access);
                    _mockRolePrivilegeLinks.Add(created);
                    existingRolePrivileges[addItem.IdPrivilege] = created;
                }

                addedCount++;
            }

            var updatedCount = 0;
            foreach (var updateItem in updateList)
            {
                existingRolePrivileges[updateItem.IdPrivilege].Access = updateItem.Access.Copy();
                updatedCount++;
            }

            var refreshedItems = BuildRolePrivilegeNodesUnsafe(role.IdRole, role.IdSystem);
            var response = new SyncRolePrivilegesResponseDto
            {
                IdRole = role.IdRole,
                IdSystem = role.IdSystem,
                Items = refreshedItems,
                AddedCount = addedCount,
                UpdatedCount = updatedCount,
                RemovedCount = removedCount,
                ReparentedCount = reparentedCount,
                ReorderedCount = reorderedCount
            };

            return Task.FromResult(MockDataOperationResult<SyncRolePrivilegesResponseDto>.Ok(response));
        }
    }

    public Task<MockDataOperationResult<int>> ReparentPrivilegesAsync(
        int idSystem,
        IReadOnlyList<PrivilegeReparentItemDto> reparentChanges)
    {
        if (idSystem <= 0)
        {
            return Task.FromResult(MockDataOperationResult<int>.Fail(
                400,
                "El identificador del sistema debe ser mayor a 0."));
        }

        if (reparentChanges is null || reparentChanges.Count == 0)
        {
            return Task.FromResult(MockDataOperationResult<int>.Fail(
                400,
                "Debe especificar al menos un cambio de jerarquía."));
        }

        if (reparentChanges.Count > SyncRolePrivilegesRequestDto.MaxPrivilegesPerSync)
        {
            return Task.FromResult(MockDataOperationResult<int>.Fail(
                400,
                $"No se pueden sincronizar más de {SyncRolePrivilegesRequestDto.MaxPrivilegesPerSync} cambios de jerarquía en una sola operación."));
        }

        lock (_usersLock)
        {
            var error = ValidateAndApplyReparentChangesUnsafe(idSystem, reparentChanges, applyChanges: true);
            if (error is not null)
            {
                return Task.FromResult(MockDataOperationResult<int>.Fail(error.Value.StatusCode, error.Value.Message));
            }

            return Task.FromResult(MockDataOperationResult<int>.Ok(reparentChanges.Count));
        }
    }

    public Task<MockDataOperationResult<SyncPrivilegesHierarchyResponseDto>> SyncPrivilegesHierarchyAsync(
        int idSystem,
        SyncPrivilegesHierarchyRequestDto request)
    {
        if (idSystem <= 0)
        {
            return Task.FromResult(MockDataOperationResult<SyncPrivilegesHierarchyResponseDto>.Fail(
                400,
                "El identificador del sistema debe ser mayor a 0."));
        }

        var dtoError = TryValidateObject(request, "La solicitud de organización de privilegios es obligatoria.");
        if (dtoError is not null)
        {
            return Task.FromResult(MockDataOperationResult<SyncPrivilegesHierarchyResponseDto>.Fail(400, dtoError));
        }

        var reparentList = request.ReparentChanges ?? new List<PrivilegeReparentItemDto>();
        var sortOrderList = request.SortOrderChanges ?? new List<PrivilegeSortOrderItemDto>();

        lock (_usersLock)
        {
            var system = _mockSystems.FirstOrDefault(s => s.IdSystem == idSystem);
            if (system is null || !IsActiveStatus(system.Status))
            {
                return Task.FromResult(MockDataOperationResult<SyncPrivilegesHierarchyResponseDto>.Fail(
                    422,
                    $"El sistema con ID {idSystem} no existe o se encuentra inactivo."));
            }

            if (reparentList.Count > 0)
            {
                var reparentError = ValidateAndApplyReparentChangesUnsafe(idSystem, reparentList, applyChanges: false);
                if (reparentError is not null)
                {
                    return Task.FromResult(MockDataOperationResult<SyncPrivilegesHierarchyResponseDto>.Fail(
                        reparentError.Value.StatusCode,
                        reparentError.Value.Message));
                }
            }

            var privilegesById = _mockAdminPrivileges.ToDictionary(p => p.IdPrivilege);
            foreach (var sortChange in sortOrderList)
            {
                var privError = ValidateActiveSystemPrivilegeUnsafe(privilegesById, sortChange.IdPrivilege, idSystem);
                if (privError is not null)
                {
                    return Task.FromResult(MockDataOperationResult<SyncPrivilegesHierarchyResponseDto>.Fail(422, privError));
                }

                if (sortChange.NewSortOrder < 0)
                {
                    return Task.FromResult(MockDataOperationResult<SyncPrivilegesHierarchyResponseDto>.Fail(
                        400,
                        "El orden del privilegio debe ser mayor o igual a 0."));
                }
            }

            var reparentedCount = 0;
            if (reparentList.Count > 0)
            {
                ValidateAndApplyReparentChangesUnsafe(idSystem, reparentList, applyChanges: true);
                reparentedCount = reparentList.Count;
            }

            var reorderedCount = 0;
            foreach (var sortChange in sortOrderList)
            {
                if (privilegesById.TryGetValue(sortChange.IdPrivilege, out var priv))
                {
                    priv.SortOrder = sortChange.NewSortOrder;
                    reorderedCount++;
                }
            }

            var orderedItems = _mockAdminPrivileges
                .Where(p => p.IdSystem == idSystem)
                .OrderBy(p => p.IdParent)
                .ThenBy(p => p.SortOrder)
                .ThenBy(p => p.GroupName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Codename, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.IdPrivilege)
                .Select(CloneAdminPrivilegeItem)
                .ToList();

            var response = new SyncPrivilegesHierarchyResponseDto
            {
                IdSystem = idSystem,
                Items = orderedItems,
                ReparentedCount = reparentedCount,
                ReorderedCount = reorderedCount
            };

            return Task.FromResult(MockDataOperationResult<SyncPrivilegesHierarchyResponseDto>.Ok(response));
        }
    }

    public Task UpsertAdminUserAsync(UserAdminItemDto user, IEnumerable<int>? linkedSystemIds = null)
    {
        ArgumentNullException.ThrowIfNull(user);

        lock (_usersLock)
        {
            var existingIndex = _mockAdminUsers.FindIndex(u => u.IdUser == user.IdUser);
            var cloned = CloneAdminUserItem(user);
            if (existingIndex >= 0)
            {
                _mockAdminUsers[existingIndex] = cloned;
            }
            else
            {
                _mockAdminUsers.Add(cloned);
            }

            if (linkedSystemIds is not null)
            {
                foreach (var sysId in linkedSystemIds.Where(id => id > 0).Distinct())
                {
                    if (!_mockUserSystemLinks.Any(us => us.IdUser == user.IdUser && us.IdSystem == sysId))
                    {
                        _mockUserSystemLinks.Add((user.IdUser, sysId));
                    }
                }
            }
        }

        return Task.CompletedTask;
    }

    public Task SetUserSystemLinkAsync(int idUser, int idSystem, bool isLinked)
    {
        if (idUser <= 0 || idSystem <= 0)
        {
            return Task.CompletedTask;
        }

        lock (_usersLock)
        {
            var exists = _mockUserSystemLinks.Any(us => us.IdUser == idUser && us.IdSystem == idSystem);
            if (isLinked && !exists)
            {
                _mockUserSystemLinks.Add((idUser, idSystem));
            }
            else if (!isLinked && exists)
            {
                _mockUserSystemLinks.RemoveAll(us => us.IdUser == idUser && us.IdSystem == idSystem);
            }
        }

        return Task.CompletedTask;
    }

    public Task UpsertRoleAsync(RoleAdminItemDto role)
    {
        ArgumentNullException.ThrowIfNull(role);

        lock (_usersLock)
        {
            var existingIndex = _mockRoles.FindIndex(r => r.IdRole == role.IdRole);
            var cloned = CloneRoleItem(role);
            if (existingIndex >= 0)
            {
                _mockRoles[existingIndex] = cloned;
            }
            else
            {
                _mockRoles.Add(cloned);
            }
        }

        return Task.CompletedTask;
    }

    public Task UpsertAdminPrivilegeAsync(PrivilegeAdminItemDto privilege)
    {
        ArgumentNullException.ThrowIfNull(privilege);

        lock (_usersLock)
        {
            var existingIndex = _mockAdminPrivileges.FindIndex(p => p.IdPrivilege == privilege.IdPrivilege);
            var cloned = CloneAdminPrivilegeItem(privilege);
            if (existingIndex >= 0)
            {
                _mockAdminPrivileges[existingIndex] = cloned;
            }
            else
            {
                _mockAdminPrivileges.Add(cloned);
            }
        }

        return Task.CompletedTask;
    }

    private UserRolesResponseDto BuildUserRolesSnapshotUnsafe(int idUser, int idSystem)
    {
        var assignedRoleIds = _mockUserRoleLinks
            .Where(ur => ur.IdUser == idUser)
            .Select(ur => ur.IdRole)
            .ToHashSet();

        var activeSystemRoles = _mockRoles
            .Where(r => r.IdSystem == idSystem && IsActiveStatus(r.Status))
            .OrderBy(r => r.Codename, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var assigned = new List<UserRoleAssignmentItemDto>();
        var available = new List<UserRoleAssignmentItemDto>();

        foreach (var role in activeSystemRoles)
        {
            var dto = MapToRoleAssignmentItem(role);
            if (assignedRoleIds.Contains(role.IdRole))
            {
                assigned.Add(dto);
            }
            else
            {
                available.Add(dto);
            }
        }

        return new UserRolesResponseDto
        {
            IdUser = idUser,
            IdSystem = idSystem,
            Assigned = assigned,
            Available = available
        };
    }

    private List<RolePrivilegeNodeDto> BuildRolePrivilegeNodesUnsafe(int idRole, int idSystem)
    {
        var assignedAccessMap = _mockRolePrivilegeLinks
            .Where(rp => rp.IdRole == idRole)
            .ToDictionary(rp => rp.IdPrivilege, rp => rp.Access);

        return _mockAdminPrivileges
            .Where(p => p.IdSystem == idSystem && IsActiveStatus(p.Status))
            .OrderBy(p => p.IdParent)
            .ThenBy(p => p.SortOrder)
            .ThenBy(p => p.GroupName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Codename, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.IdPrivilege)
            .Select(p =>
            {
                var isAssigned = assignedAccessMap.TryGetValue(p.IdPrivilege, out var access);
                return new RolePrivilegeNodeDto
                {
                    IdPrivilege = p.IdPrivilege,
                    IdSystem = p.IdSystem,
                    IdParent = p.IdParent,
                    Codename = p.Codename,
                    GroupName = p.GroupName,
                    Title = p.Title,
                    Action = p.Action,
                    Icon = p.Icon,
                    SortOrder = p.SortOrder,
                    Status = p.Status,
                    IsAssigned = isAssigned,
                    Access = isAssigned && access is not null ? access.Copy() : PrivilegeAccessDto.None()
                };
            })
            .ToList();
    }

    private (int StatusCode, string Message)? ValidateAndApplyReparentChangesUnsafe(
        int idSystem,
        IReadOnlyList<PrivilegeReparentItemDto> reparentChanges,
        bool applyChanges)
    {
        var system = _mockSystems.FirstOrDefault(s => s.IdSystem == idSystem);
        if (system is null || !IsActiveStatus(system.Status))
        {
            return (422, $"El sistema con ID {idSystem} no existe o se encuentra inactivo.");
        }

        var seenIds = new HashSet<int>();
        foreach (var change in reparentChanges)
        {
            if (change is null || change.IdPrivilege <= 0)
            {
                return (400, "Los privilegios con cambio de padre deben tener un identificador mayor a 0.");
            }

            if (change.NewIdParent < 0)
            {
                return (400, "El identificador del privilegio padre debe ser mayor o igual a 0.");
            }

            if (change.IdPrivilege == change.NewIdParent)
            {
                return (422, "Un privilegio no puede asignarse como su propio padre jerárquico.");
            }

            if (!seenIds.Add(change.IdPrivilege))
            {
                return (400, $"El privilegio con ID {change.IdPrivilege} se encuentra duplicado en los cambios de jerarquía.");
            }
        }

        var privilegesById = _mockAdminPrivileges.ToDictionary(p => p.IdPrivilege);

        foreach (var change in reparentChanges)
        {
            if (!privilegesById.TryGetValue(change.IdPrivilege, out var privilege))
            {
                return (422, $"El privilegio con ID {change.IdPrivilege} no existe.");
            }

            if (privilege.IdSystem != idSystem)
            {
                return (422, $"El privilegio '{privilege.Codename}' no pertenece al sistema seleccionado.");
            }

            if (!IsActiveStatus(privilege.Status))
            {
                return (422, $"El privilegio '{privilege.Codename}' se encuentra inactivo.");
            }

            if (change.NewIdParent > 0)
            {
                if (!privilegesById.TryGetValue(change.NewIdParent, out var parent) || !IsActiveStatus(parent.Status))
                {
                    return (422, $"El privilegio padre con ID {change.NewIdParent} no existe o se encuentra inactivo.");
                }

                if (parent.IdSystem != idSystem)
                {
                    return (422, $"El privilegio padre '{parent.Codename}' pertenece a otro sistema.");
                }
            }
        }

        // Construir el grafo resultante de padres para todos los privilegios del sistema y detectar cualquier ciclo
        var resultingParents = _mockAdminPrivileges
            .Where(p => p.IdSystem == idSystem)
            .ToDictionary(p => p.IdPrivilege, p => p.IdParent);

        foreach (var change in reparentChanges)
        {
            resultingParents[change.IdPrivilege] = change.NewIdParent;
        }

        var visitedInPath = new HashSet<int>();
        foreach (var startId in resultingParents.Keys)
        {
            visitedInPath.Clear();
            visitedInPath.Add(startId);

            var currentParentId = resultingParents[startId];
            while (currentParentId > 0)
            {
                if (!visitedInPath.Add(currentParentId))
                {
                    return (422, "Dependencia jerárquica circular detectada en la relación de privilegios.");
                }

                if (!resultingParents.TryGetValue(currentParentId, out currentParentId))
                {
                    break;
                }
            }
        }

        if (applyChanges)
        {
            foreach (var change in reparentChanges)
            {
                privilegesById[change.IdPrivilege].IdParent = change.NewIdParent;
            }
        }

        return null;
    }

    private static string? ValidateActiveSystemPrivilegeUnsafe(
        IReadOnlyDictionary<int, PrivilegeAdminItemDto> privilegesById,
        int idPrivilege,
        int expectedIdSystem)
    {
        if (!privilegesById.TryGetValue(idPrivilege, out var privilege))
        {
            return $"El privilegio con ID {idPrivilege} no existe en el sistema.";
        }

        if (privilege.IdSystem != expectedIdSystem)
        {
            return $"El privilegio '{privilege.Codename}' pertenece a otro sistema.";
        }

        if (!IsActiveStatus(privilege.Status))
        {
            return $"El privilegio '{privilege.Codename}' se encuentra inactivo.";
        }

        return null;
    }

    private static string? TryValidateObject<T>(T? instance, string nullErrorMessage) where T : class
    {
        if (instance is null)
        {
            return nullErrorMessage;
        }

        var results = new List<ValidationResult>();
        var context = new ValidationContext(instance);
        if (!Validator.TryValidateObject(instance, context, results, validateAllProperties: true))
        {
            return results.FirstOrDefault()?.ErrorMessage ?? nullErrorMessage;
        }

        return null;
    }

    private static bool IsActiveStatus(string? status) =>
        string.Equals(status, "A", StringComparison.OrdinalIgnoreCase);

    private static UserRoleAssignmentItemDto MapToRoleAssignmentItem(RoleAdminItemDto role) => new()
    {
        IdRole = role.IdRole,
        IdSystem = role.IdSystem,
        Codename = role.Codename,
        Name = role.Name,
        Description = role.Description,
        IsAdmin = role.IsAdmin,
        Status = role.Status
    };

    private static RoleAdminItemDto CloneRoleItem(RoleAdminItemDto r) => new()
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
    };

    private static UserAdminItemDto CloneAdminUserItem(UserAdminItemDto u) => new()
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
    };

    private static PrivilegeAdminItemDto CloneAdminPrivilegeItem(PrivilegeAdminItemDto p) => new()
    {
        IdPrivilege = p.IdPrivilege,
        IdSystem = p.IdSystem,
        IdParent = p.IdParent,
        Codename = p.Codename,
        Title = p.Title,
        GroupName = p.GroupName,
        Action = p.Action,
        Icon = p.Icon,
        SortOrder = p.SortOrder,
        Status = p.Status
    };

    private List<PrivilegeAdminItemDto> BuildSeedAdminPrivileges()
    {
        var items = new List<PrivilegeAdminItemDto>();

        foreach (var p in _mockPrivileges.Concat(_defaultSecurityPrivileges))
        {
            items.Add(new PrivilegeAdminItemDto
            {
                IdPrivilege = p.Id,
                IdSystem = MicroIdBaseSystemId,
                IdParent = p.IdParent,
                Codename = p.Codename,
                Title = p.Title,
                GroupName = string.IsNullOrWhiteSpace(p.Group) ? "General" : p.Group,
                Action = string.IsNullOrWhiteSpace(p.Action) ? $"menu/{p.Codename}" : p.Action,
                Icon = p.Icon,
                Status = "A"
            });
        }

        // Privilegio inactivo en MICROID y privilegio activo cuyo padre está inactivo (prueba de nodo huérfano CA-05)
        items.Add(new PrivilegeAdminItemDto
        {
            IdPrivilege = 299,
            IdSystem = MicroIdBaseSystemId,
            IdParent = 3,
            Codename = "adm_legacy_audit",
            Title = "Auditoría Histórica",
            GroupName = "Seguridad",
            Action = "/admsec/legacy",
            Icon = "icons/info.svg",
            Status = "I"
        });
        items.Add(new PrivilegeAdminItemDto
        {
            IdPrivilege = 300,
            IdSystem = MicroIdBaseSystemId,
            IdParent = 299,
            Codename = "adm_orphan_tool",
            Title = "Herramienta de Diagnóstico",
            GroupName = "Seguridad",
            Action = "/admsec/diagnostics",
            Icon = "icons/info.svg",
            Status = "A"
        });

        // Privilegios semilla del sistema 2 (VOGEL_PORTAL)
        items.Add(new PrivilegeAdminItemDto
        {
            IdPrivilege = 501,
            IdSystem = 2,
            IdParent = 0,
            Codename = "portal_home",
            Title = "Inicio Portal",
            GroupName = "Portal",
            Action = "/portal/home",
            Icon = "icons/menu.svg",
            Status = "A"
        });
        items.Add(new PrivilegeAdminItemDto
        {
            IdPrivilege = 502,
            IdSystem = 2,
            IdParent = 501,
            Codename = "portal_content",
            Title = "Gestión de Contenido",
            GroupName = "Contenido",
            Action = "/portal/content",
            Icon = "icons/edit.svg",
            Status = "A"
        });
        items.Add(new PrivilegeAdminItemDto
        {
            IdPrivilege = 503,
            IdSystem = 2,
            IdParent = 501,
            Codename = "portal_reports",
            Title = "Reportes del Portal",
            GroupName = "Reportes",
            Action = "/portal/reports",
            Icon = "icons/file-pdf.svg",
            Status = "A"
        });

        // Privilegio semilla del sistema 3 (VOGEL_ERP)
        items.Add(new PrivilegeAdminItemDto
        {
            IdPrivilege = 601,
            IdSystem = 3,
            IdParent = 0,
            Codename = "erp_home",
            Title = "Tablero ERP",
            GroupName = "ERP",
            Action = "/erp/dashboard",
            Icon = "icons/systems.svg",
            Status = "A"
        });

        return items;
    }

    private static List<MockRolePrivilegeRecord> BuildSeedRolePrivilegeLinks()
    {
        var menuAccess = new PrivilegeAccessDto { Read = true, Execute = true };
        var crudFullAccess = new PrivilegeAccessDto
        {
            Read = true,
            Create = true,
            Modify = true,
            Delete = true,
            Execute = true
        };
        var operatorCrudAccess = new PrivilegeAccessDto
        {
            Read = true,
            Create = true,
            Modify = true,
            Execute = true
        };

        return new List<MockRolePrivilegeRecord>
        {
            // Rol 1: microid_admin (IdSystem = 1)
            new(1, 1, menuAccess),
            new(1, 3, menuAccess),
            new(1, 204, crudFullAccess),
            new(1, 205, crudFullAccess),
            new(1, 206, crudFullAccess),
            new(1, 207, crudFullAccess),
            new(1, 201, menuAccess),
            new(1, 2011, PrivilegeAccessDto.All()),

            // Rol 2: sec_operator (IdSystem = 1)
            new(2, 1, menuAccess),
            new(2, 3, menuAccess),
            new(2, 206, operatorCrudAccess),
            new(2, 207, operatorCrudAccess),

            // Rol 3: sec_auditor (IdSystem = 1)
            new(3, 1, PrivilegeAccessDto.DefaultAssociated()),
            new(3, 3, PrivilegeAccessDto.DefaultAssociated()),
            new(3, 204, PrivilegeAccessDto.DefaultAssociated()),
            new(3, 205, PrivilegeAccessDto.DefaultAssociated()),
            new(3, 206, PrivilegeAccessDto.DefaultAssociated()),
            new(3, 207, PrivilegeAccessDto.DefaultAssociated()),

            // Rol 5: portal_admin (IdSystem = 2)
            new(5, 501, PrivilegeAccessDto.All()),
            new(5, 502, PrivilegeAccessDto.All()),

            // Rol 6: portal_editor (IdSystem = 2)
            new(6, 501, menuAccess),
            new(6, 502, operatorCrudAccess),

            // Rol 7: erp_admin (IdSystem = 3)
            new(7, 601, PrivilegeAccessDto.All())
        };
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
