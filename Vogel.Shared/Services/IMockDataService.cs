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
}
