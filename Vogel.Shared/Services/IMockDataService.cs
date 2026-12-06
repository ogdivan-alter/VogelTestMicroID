using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Shared.Services;

/// <summary>
/// Resultado de la operación simulada de cambio de contraseña en modo Mock.
/// </summary>
public sealed record MockChangePasswordResult(
    bool Success,
    int StatusCode,
    string Message,
    string Locked = UserLockStatus.None);

/// <summary>
/// Resultado tipado genérico para operaciones administrativas en memoria sobre <see cref="IMockDataService"/>.
/// </summary>
public sealed record MockDataOperationResult<T>(
    bool Success,
    int StatusCode,
    T? Data,
    string? ErrorMessage = null)
{
    public static MockDataOperationResult<T> Ok(T data, int statusCode = 200) =>
        new(true, statusCode, data, null);

    public static MockDataOperationResult<T> Fail(int statusCode, string errorMessage) =>
        new(false, statusCode, default, errorMessage);
}

/// <summary>
/// Contrato del servicio de datos simulados (Mock) para usuarios, privilegios, sistemas, roles y bloques de trabajo.
/// Requerido para el modo AuthProvider = "Mock".
/// </summary>
public interface IMockDataService
{
    /// <summary>
    /// Simula el proceso de autenticación de un usuario con validación de credenciales.
    /// </summary>
    /// <param name="request">Credenciales e información de login.</param>
    /// <returns>Resultado con éxito o fallo y usuario con sus privilegios.</returns>
    Task<LoginResponseDto> AuthenticateAsync(LoginRequestDto request);

    /// <summary>
    /// Obtiene un usuario simulado por su nombre de usuario.
    /// </summary>
    Task<User?> GetUserByUsernameAsync(string username);

    /// <summary>
    /// Obtiene las opciones de menú raíz (cuyo IdParent es 0).
    /// </summary>
    Task<List<Privilege>> GetRootPrivilegesAsync();

    /// <summary>
    /// Obtiene las subopciones subordinadas a un privilegio padre.
    /// </summary>
    Task<List<Privilege>> GetSubPrivilegesAsync(int parentId);

    /// <summary>
    /// Obtiene un privilegio específico a partir de su identificador numérico.
    /// </summary>
    Task<Privilege?> GetPrivilegeByIdAsync(int id);

    /// <summary>
    /// Obtiene un privilegio específico a partir de su nombre clave.
    /// </summary>
    Task<Privilege?> GetPrivilegeByCodenameAsync(string codename);

    /// <summary>
    /// Obtiene la configuración de una entidad de trabajo maestro-detalle (BlockWork).
    /// </summary>
    Task<BlockWork?> GetBlockWorkAsync(string codename);

    /// <summary>
    /// Obtiene datos de detalle simulados para la tabla paginada de ListViewFrame.
    /// </summary>
    Task<(List<Dictionary<string, object>> Items, int TotalCount)> GetDetailDataPagedAsync(string blockWorkCodename, int pageNumber, int pageSize);

    /// <summary>
    /// Obtiene una copia de los sistemas soportados semilla para el modo Mock.
    /// </summary>
    Task<List<SystemAdminItemDto>> GetSupportedSystemsAsync();

    /// <summary>
    /// Obtiene una copia de los roles semilla para el modo Mock.
    /// </summary>
    Task<List<RoleAdminItemDto>> GetRolesAsync();

    /// <summary>
    /// Obtiene una copia del catálogo administrativo de usuarios semilla para el modo Mock.
    /// </summary>
    Task<List<UserAdminItemDto>> GetAdminUsersAsync();

    /// <summary>
    /// Obtiene una copia de las vinculaciones usuario-sistema semilla (user_system) en modo Mock.
    /// </summary>
    Task<List<(int IdUser, int IdSystem)>> GetUserSystemLinksAsync();

    /// <summary>
    /// Obtiene una copia de las asignaciones usuario-rol semilla (user_role) en modo Mock.
    /// </summary>
    Task<List<(int IdUser, int IdRole)>> GetUserRoleLinksAsync();

    /// <summary>
    /// Evalúa sobre el modelo semilla Mock si el usuario indicado está activo, vinculado al sistema
    /// MICROID (IdSystem = 1, activo) y posee al menos un rol activo con IsAdmin = true en MICROID.
    /// </summary>
    Task<bool> HasActiveMicroIdAdminRoleAsync(string username);

    /// <summary>
    /// Evalúa sobre el modelo semilla Mock si el usuario indicado está activo, vinculado al sistema
    /// especificado (activo) y posee al menos un rol activo de administrador en dicho sistema.
    /// </summary>
    Task<bool> HasActiveSystemAdminRoleAsync(string username, int idSystem);

    /// <summary>
    /// Simula el cambio de contraseña de un usuario en memoria: valida la contraseña actual,
    /// rechaza usuarios bloqueados por seguridad (<c>locked = 'S'</c>) o con autenticación externa,
    /// actualiza la contraseña y transiciona <c>locked</c> de <c>'P'</c> a <c>'N'</c>.
    /// </summary>
    Task<MockChangePasswordResult> ChangePasswordAsync(string username, string currentPassword, string newPassword);

    /// <summary>
    /// Obtiene una copia del catálogo administrativo de privilegios en memoria (opcionalmente filtrado por sistema).
    /// </summary>
    Task<List<PrivilegeAdminItemDto>> GetAdminPrivilegesAsync(int? idSystem = null);

    /// <summary>
    /// Obtiene una copia de las asociaciones rol-privilegio (<c>role_privilege</c>) con su matriz <see cref="PrivilegeAccessDto"/>.
    /// </summary>
    Task<List<(int IdRole, int IdPrivilege, PrivilegeAccessDto Access)>> GetRolePrivilegeLinksAsync(int? idRole = null);

    /// <summary>
    /// Consulta todos los roles activos (<c>Status == "A"</c>) asignables pertenecientes al sistema indicado.
    /// </summary>
    Task<MockDataOperationResult<List<UserRoleAssignmentItemDto>>> GetAssignableRolesAsync(int idSystem);

    /// <summary>
    /// Consulta los roles activos asignados y disponibles de un usuario activo en el sistema indicado.
    /// </summary>
    Task<MockDataOperationResult<UserRolesResponseDto>> GetUserRolesAsync(int idUser, int idSystem);

    /// <summary>
    /// Sincroniza de forma atómica las asignaciones <c>user_role</c> de un usuario en un sistema,
    /// validando usuario activo, sistema activo, pertenencia de roles activos al sistema y auto-asociación
    /// en <c>user_system</c> con verificación de compatibilidad de <c>sysauth</c>.
    /// </summary>
    Task<MockDataOperationResult<SyncUserRolesResponseDto>> SyncUserRolesAsync(
        int idUser,
        int idSystem,
        SyncUserRolesRequestDto request);

    /// <summary>
    /// Obtiene todos los privilegios activos del sistema al que pertenece el rol junto con su estado de asociación
    /// y matriz <see cref="PrivilegeAccessDto"/>.
    /// </summary>
    Task<MockDataOperationResult<RolePrivilegesTreeResponseDto>> GetRolePrivilegesTreeAsync(
        int idRole,
        int? expectedIdSystem = null);

    /// <summary>
    /// Sincroniza de forma atómica los cambios de jerarquía (<c>ReparentChanges</c>) y las altas, modificaciones
    /// y bajas en <c>role_privilege</c> para un rol activo, previniendo ciclos en el grafo resultante.
    /// </summary>
    Task<MockDataOperationResult<SyncRolePrivilegesResponseDto>> SyncRolePrivilegesAsync(
        int idRole,
        SyncRolePrivilegesRequestDto request,
        int? expectedIdSystem = null);

    /// <summary>
    /// Reasigna en lote el <c>IdParent</c> de privilegios activos de un sistema (<c>0</c> = raíz),
    /// validando existencia, estado activo, pertenencia al mismo <c>idSystem</c>, no auto-referencia y ausencia de ciclos.
    /// </summary>
    Task<MockDataOperationResult<int>> ReparentPrivilegesAsync(
        int idSystem,
        IReadOnlyList<PrivilegeReparentItemDto> reparentChanges);

    /// <summary>
    /// Sincroniza en lote cambios de jerarquía (<c>ReparentChanges</c>) y/o orden (<c>SortOrderChanges</c>)
    /// sobre privilegios activos de un sistema, validando existencia, estado activo, anti-ciclos y orden &gt;= 0.
    /// </summary>
    Task<MockDataOperationResult<SyncPrivilegesHierarchyResponseDto>> SyncPrivilegesHierarchyAsync(
        int idSystem,
        SyncPrivilegesHierarchyRequestDto request);

    /// <summary>
    /// Inserta o actualiza un usuario administrativo en el almacén Mock compartido y opcionalmente vincula sistemas.
    /// </summary>
    Task UpsertAdminUserAsync(UserAdminItemDto user, IEnumerable<int>? linkedSystemIds = null);

    /// <summary>
    /// Agrega o elimina el vínculo <c>user_system</c> en el almacén Mock compartido.
    /// </summary>
    Task SetUserSystemLinkAsync(int idUser, int idSystem, bool isLinked);

    /// <summary>
    /// Inserta o actualiza un rol en el almacén Mock compartido.
    /// </summary>
    Task UpsertRoleAsync(RoleAdminItemDto role);

    /// <summary>
    /// Inserta o actualiza un privilegio administrativo en el almacén Mock compartido.
    /// </summary>
    Task UpsertAdminPrivilegeAsync(PrivilegeAdminItemDto privilege);
}
