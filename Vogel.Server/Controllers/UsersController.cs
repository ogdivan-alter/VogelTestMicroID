using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Vogel.Server.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;

namespace Vogel.Server.Controllers;

/// <summary>
/// Controlador BFF agnóstico al proveedor para la administración de usuarios del sistema configurado.
/// Autoriza cada operación mediante <see cref="IPrivilegeAuthorizationService"/> resolviendo el privilegio
/// por la ruta/acción del módulo (/admsec/user). Nunca registra contraseñas en logs.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Route("api/v1/[controller]")]
public class UsersController : ControllerBase
{
    private const string ModuleAction = "/admsec/user";

    private const int MaxUsernameLength = 100;
    private const int MaxPasswordLength = 128;
    private const int MaxAliasLength = 50;
    private const int MaxFirstNameLength = 100;
    private const int MaxLastNameLength = 100;
    private const int MaxEmailLength = 150;
    private const int MaxAvatarLength = 500;
    private const int MaxSearchLength = 150;
    private const int MaxSearchTermLength = 100;
    private const int MaxDelDescriptionLength = 500;

    private static readonly EmailAddressAttribute EmailValidator = new();

    private static readonly HashSet<string> AllowedSysauthMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "self",
        "LDAP",
        "OIDC"
    };

    private static readonly HashSet<string> AllowedMfaModes = new(StringComparer.OrdinalIgnoreCase)
    {
        "NO",
        "TOTP",
        "EMAIL"
    };

    private readonly IUserAdminProviderService _userAdminProvider;
    private readonly ISystemAdminAuthorizationService _systemAdminAuthorization;
    private readonly IPrivilegeAuthorizationService _privilegeAuthorization;
    private readonly ILogger<UsersController> _logger;

    public UsersController(
        IUserAdminProviderService userAdminProvider,
        ISystemAdminAuthorizationService systemAdminAuthorization,
        IPrivilegeAuthorizationService privilegeAuthorization,
        ILogger<UsersController> logger)
    {
        _userAdminProvider = userAdminProvider;
        _systemAdminAuthorization = systemAdminAuthorization;
        _privilegeAuthorization = privilegeAuthorization;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? status = null,
        [FromQuery] string? sysauth = null,
        [FromQuery] string? search = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a GET /api/users rechazada: token de sesión no proporcionado.");
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Read);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (!string.IsNullOrWhiteSpace(search) && search.Trim().Length > MaxSearchLength)
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                $"El filtro de búsqueda no puede exceder los {MaxSearchLength} caracteres."));
        }

        var result = await _userAdminProvider.ListUsersAsync(
            token,
            status,
            sysauth,
            search,
            HttpContext.RequestAborted,
            targetSystemId: null);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al consultar los usuarios del sistema."));
        }

        return Ok(result.Data);
    }

    [HttpGet("search")]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> Search([FromQuery] string? term = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a GET /api/users/search rechazada: token de sesión no proporcionado.");
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Create);
        if (authFailure is not null)
        {
            return authFailure;
        }

        var trimmedTerm = term?.Trim() ?? string.Empty;
        if (trimmedTerm.Length > MaxSearchTermLength)
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                $"El término de búsqueda no puede exceder los {MaxSearchTermLength} caracteres."));
        }

        var result = await _userAdminProvider.SearchGlobalUsersAsync(
            token,
            trimmedTerm,
            HttpContext.RequestAborted);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al buscar usuarios existentes."));
        }

        return Ok(result.Data);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a GET /api/users/{UserId} rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Read);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        var result = await _userAdminProvider.GetUserAsync(token, id, HttpContext.RequestAborted, targetSystemId: null);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al consultar el detalle del usuario."));
        }

        return Ok(result.Data);
    }

    [HttpPost]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> Create([FromBody] CreateUserRequestDto? request)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a POST /api/users rechazada: token de sesión no proporcionado.");
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Create);
        if (authFailure is not null)
        {
            return authFailure;
        }

        var validationError = ValidateCreatePayload(request);
        if (validationError is not null || request is null)
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                validationError ?? "Los datos del usuario son obligatorios."));
        }

        var result = await _userAdminProvider.CreateUserAsync(token, request, HttpContext.RequestAborted, targetSystemId: null);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al crear el usuario."));
        }

        return StatusCode(StatusCodes.Status201Created, result.Data);
    }

    [HttpPost("{id:int}/enroll")]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> Enroll(int id, [FromBody] EnrollExistingUserRequestDto? request)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a POST /api/users/{UserId}/enroll rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Create);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        var validationError = ValidateEnrollPayload(request);
        if (validationError is not null || request is null || !ModelState.IsValid)
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                validationError ?? ExtractFirstModelStateError() ?? "Los datos del usuario son obligatorios."));
        }

        var result = await _userAdminProvider.EnrollExistingUserAsync(token, id, request, HttpContext.RequestAborted);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al asociar el usuario al sistema actual."));
        }

        return Ok(result.Data);
    }

    [HttpPut("{id:int}")]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateUserRequestDto? request)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a PUT /api/users/{UserId} rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Modify);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        var validationError = ValidateUpdatePayload(request);
        if (validationError is not null || request is null)
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                validationError ?? "Los datos del usuario son obligatorios."));
        }

        var result = await _userAdminProvider.UpdateUserAsync(token, id, request, HttpContext.RequestAborted, targetSystemId: null);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al actualizar el usuario."));
        }

        return Ok(result.Data);
    }

    [HttpDelete("{id:int}")]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> Deactivate(
        int id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DeactivateUserRequestDto? request = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a DELETE /api/users/{UserId} rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Delete);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        if (request?.DelDescription is { Length: > MaxDelDescriptionLength })
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                $"El motivo no puede exceder los {MaxDelDescriptionLength} caracteres."));
        }

        var result = await _userAdminProvider.DeactivateUserAsync(token, id, request, HttpContext.RequestAborted, targetSystemId: null);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al desasociar el usuario del sistema."));
        }

        return Ok(result.Data);
    }

    [HttpPost("{id:int}/reactivate")]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> Reactivate(int id)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a POST /api/users/{UserId}/reactivate rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Create);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        var result = await _userAdminProvider.ReactivateUserAsync(token, id, HttpContext.RequestAborted, targetSystemId: null);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al reactivar el usuario."));
        }

        return Ok(result.Data);
    }

    [HttpGet("{id:int}/systems")]
    public async Task<IActionResult> GetSystems(int id)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a GET /api/users/{UserId}/systems rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeMicroIdSystemsActionAsync(token, PrivilegeAction.Read);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        var result = await _userAdminProvider.GetUserSystemsAsync(token, id, HttpContext.RequestAborted);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al consultar los sistemas del usuario."));
        }

        return Ok(result.Data);
    }

    [HttpPut("{id:int}/systems")]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> SyncSystems(int id, [FromBody] SyncUserSystemsRequestDto? request)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a PUT /api/users/{UserId}/systems rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeMicroIdSystemsActionAsync(token, PrivilegeAction.Modify);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        var validationError = ValidateSyncSystemsPayload(request);
        if (validationError is not null || request is null || !ModelState.IsValid)
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                validationError ?? ExtractFirstModelStateError() ?? "La solicitud de sincronización de sistemas no es válida."));
        }

        var result = await _userAdminProvider.SyncUserSystemsAsync(token, id, request, HttpContext.RequestAborted);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al actualizar los sistemas del usuario."));
        }

        return Ok(result.Data);
    }

    [HttpGet("assignable-roles")]
    public async Task<IActionResult> ListAssignableRoles()
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a GET /api/users/assignable-roles rechazada: token de sesión no proporcionado.");
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeAnyModuleActionAsync(token, PrivilegeAction.Create, PrivilegeAction.Modify);
        if (authFailure is not null)
        {
            return authFailure;
        }

        var result = await _userAdminProvider.ListAssignableRolesAsync(token, HttpContext.RequestAborted);
        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al consultar los roles asignables del sistema."));
        }

        return Ok(result.Data);
    }

    [HttpGet("{id:int}/roles")]
    public async Task<IActionResult> GetRoles(int id)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a GET /api/users/{UserId}/roles rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Modify);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        var result = await _userAdminProvider.GetUserRolesAsync(token, id, HttpContext.RequestAborted);
        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al consultar los roles del usuario."));
        }

        return Ok(result.Data);
    }

    [HttpPut("{id:int}/roles")]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> SyncRoles(int id, [FromBody] SyncUserRolesRequestDto? request)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a PUT /api/users/{UserId}/roles rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var hasDisassociations = request?.DisassociateRoleIds is { Count: > 0 };
        var authFailure = hasDisassociations
            ? await AuthorizeModuleActionAsync(token, PrivilegeAction.Modify)
            : await AuthorizeAnyModuleActionAsync(token, PrivilegeAction.Modify, PrivilegeAction.Create);

        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        var validationError = ValidateSyncRolesPayload(request);
        if (validationError is not null || request is null || !ModelState.IsValid)
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                validationError ?? ExtractFirstModelStateError() ?? "La solicitud de sincronización de roles no es válida."));
        }

        var result = await _userAdminProvider.SyncUserRolesAsync(token, id, request, HttpContext.RequestAborted);
        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al actualizar los roles del usuario."));
        }

        return Ok(result.Data);
    }

    private async Task<IActionResult?> AuthorizeModuleActionAsync(
        string token,
        PrivilegeAction requiredAction)
    {
        var adminAuth = await _systemAdminAuthorization.AuthorizeConfiguredSystemAdminAsync(
            token,
            HttpContext.RequestAborted);

        if (!adminAuth.IsAuthorized)
        {
            return StatusCode(
                adminAuth.StatusCode,
                adminAuth.Error ?? new BackendErrorDto(
                    adminAuth.StatusCode,
                    "Acceso restringido exclusivamente a administradores del sistema."));
        }

        var authResult = await _privilegeAuthorization.AuthorizeByActionAsync(
            token,
            ModuleAction,
            requiredAction,
            HttpContext.RequestAborted);

        if (!authResult.IsAuthorized)
        {
            return StatusCode(
                authResult.StatusCode,
                authResult.Error ?? new BackendErrorDto(
                    authResult.StatusCode,
                    "No cuenta con permisos suficientes para realizar esta operación."));
        }

        return null;
    }

    private async Task<IActionResult?> AuthorizeAnyModuleActionAsync(
        string token,
        params PrivilegeAction[] allowedActions)
    {
        var adminAuth = await _systemAdminAuthorization.AuthorizeConfiguredSystemAdminAsync(
            token,
            HttpContext.RequestAborted);

        if (!adminAuth.IsAuthorized)
        {
            return StatusCode(
                adminAuth.StatusCode,
                adminAuth.Error ?? new BackendErrorDto(
                    adminAuth.StatusCode,
                    "Acceso restringido exclusivamente a administradores del sistema."));
        }

        PrivilegeAuthorizationResult? lastFailure = null;
        foreach (var action in allowedActions)
        {
            var authResult = await _privilegeAuthorization.AuthorizeByActionAsync(
                token,
                ModuleAction,
                action,
                HttpContext.RequestAborted);

            if (authResult.IsAuthorized)
            {
                return null;
            }

            if (lastFailure is null || authResult.StatusCode == StatusCodes.Status401Unauthorized)
            {
                lastFailure = authResult;
            }
        }

        var statusCode = lastFailure?.StatusCode ?? StatusCodes.Status403Forbidden;
        return StatusCode(
            statusCode,
            lastFailure?.Error ?? new BackendErrorDto(
                statusCode,
                "No cuenta con permisos suficientes para realizar esta operación."));
    }

    private async Task<IActionResult?> AuthorizeMicroIdSystemsActionAsync(
        string token,
        PrivilegeAction requiredAction)
    {
        var microIdAuth = await _systemAdminAuthorization.AuthorizeMicroIdSystemManagementSessionAsync(
            token,
            HttpContext.RequestAborted);

        if (!microIdAuth.IsAuthorized)
        {
            return StatusCode(
                microIdAuth.StatusCode,
                microIdAuth.Error ?? new BackendErrorDto(
                    microIdAuth.StatusCode,
                    "Acceso restringido exclusivamente a administradores del sistema."));
        }

        var authResult = await _privilegeAuthorization.AuthorizeByActionAsync(
            token,
            ModuleAction,
            requiredAction,
            HttpContext.RequestAborted);

        if (!authResult.IsAuthorized)
        {
            return StatusCode(
                authResult.StatusCode,
                authResult.Error ?? new BackendErrorDto(
                    authResult.StatusCode,
                    "No cuenta con permisos suficientes para realizar esta operación."));
        }

        return null;
    }

    private static string? ValidateCreatePayload(CreateUserRequestDto? request)
    {
        if (request is null)
        {
            return "Los datos del usuario son obligatorios.";
        }

        if (string.IsNullOrWhiteSpace(request.Username))
        {
            return "El nombre de usuario es obligatorio.";
        }

        if (request.Username.Trim().Length > MaxUsernameLength)
        {
            return $"El nombre de usuario no puede exceder los {MaxUsernameLength} caracteres.";
        }

        var normalizedSysauth = request.Sysauth?.Trim() ?? string.Empty;
        if (!AllowedSysauthMethods.Contains(normalizedSysauth))
        {
            return "Seleccione un método de autenticación válido (Interna, Directorio Activo o Proveedor Externo).";
        }

        if (string.Equals(normalizedSysauth, "self", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(request.Password))
            {
                return "La contraseña es obligatoria para la autenticación interna.";
            }

            if (request.Password.Length > MaxPasswordLength)
            {
                return $"La contraseña no puede exceder los {MaxPasswordLength} caracteres.";
            }
        }
        else if (!string.IsNullOrEmpty(request.Password) && request.Password.Length > MaxPasswordLength)
        {
            return $"La contraseña no puede exceder los {MaxPasswordLength} caracteres.";
        }

        return ValidateCommonFields(
            request.Mfa,
            request.Alias,
            request.FirstName,
            request.LastName,
            request.Email,
            request.Avatar);
    }

    private static string? ValidateUpdatePayload(UpdateUserRequestDto? request)
    {
        if (request is null)
        {
            return "Los datos del usuario son obligatorios.";
        }

        var normalizedSysauth = request.Sysauth?.Trim() ?? string.Empty;
        if (!AllowedSysauthMethods.Contains(normalizedSysauth))
        {
            return "Seleccione un método de autenticación válido (Interna, Directorio Activo o Proveedor Externo).";
        }

        return ValidateCommonFields(
            request.Mfa,
            request.Alias,
            request.FirstName,
            request.LastName,
            request.Email,
            request.Avatar);
    }

    private static string? ValidateEnrollPayload(EnrollExistingUserRequestDto? request)
    {
        if (request is null)
        {
            return "Los datos del usuario son obligatorios.";
        }

        var normalizedSysauth = request.Sysauth?.Trim() ?? string.Empty;
        if (!AllowedSysauthMethods.Contains(normalizedSysauth))
        {
            return "Seleccione un método de autenticación válido (Interna, Directorio Activo o Proveedor Externo).";
        }

        return ValidateCommonFields(
            request.Mfa,
            request.Alias,
            request.FirstName,
            request.LastName,
            request.Email,
            request.Avatar);
    }

    private static string? ValidateSyncSystemsPayload(SyncUserSystemsRequestDto? request)
    {
        if (request is null)
        {
            return "La solicitud de sincronización de sistemas es obligatoria.";
        }

        var associateIds = request.AssociateSystemIds ?? new List<int>();
        var disassociateIds = request.DisassociateSystemIds ?? new List<int>();

        if (associateIds.Any(id => id <= 0))
        {
            return "Los sistemas seleccionados para asociar no son válidos.";
        }

        if (disassociateIds.Any(id => id <= 0))
        {
            return "Los sistemas seleccionados para desasociar no son válidos.";
        }

        if (associateIds.Intersect(disassociateIds).Any())
        {
            return "No es posible asociar y desasociar el mismo sistema en la misma operación.";
        }

        return null;
    }

    private static string? ValidateSyncRolesPayload(SyncUserRolesRequestDto? request)
    {
        if (request is null)
        {
            return "La solicitud de sincronización de roles es obligatoria.";
        }

        var associateIds = request.AssociateRoleIds ?? new List<int>();
        var disassociateIds = request.DisassociateRoleIds ?? new List<int>();

        if (associateIds.Count == 0 && disassociateIds.Count == 0)
        {
            return "Debe especificar al menos un rol para asociar o desasociar.";
        }

        if (associateIds.Count + disassociateIds.Count > SyncUserRolesRequestDto.MaxRolesPerSync)
        {
            return $"No se pueden procesar más de {SyncUserRolesRequestDto.MaxRolesPerSync} roles en una sola operación.";
        }

        if (associateIds.Any(id => id <= 0) || disassociateIds.Any(id => id <= 0))
        {
            return "Los roles seleccionados deben tener identificadores mayores a 0.";
        }

        if (associateIds.Intersect(disassociateIds).Any())
        {
            return "No es posible asociar y desasociar el mismo rol en la misma operación.";
        }

        return null;
    }

    private string? ExtractFirstModelStateError()
    {
        return ModelState.Values
            .SelectMany(v => v.Errors)
            .Select(e => e.ErrorMessage)
            .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));
    }

    private static string? ValidateCommonFields(
        string? mfa,
        string? alias,
        string? firstName,
        string? lastName,
        string? email,
        string? avatar)
    {
        var normalizedMfa = mfa?.Trim() ?? string.Empty;
        if (!AllowedMfaModes.Contains(normalizedMfa))
        {
            return "Seleccione una opción válida de verificación en dos pasos.";
        }

        if (!string.IsNullOrWhiteSpace(alias) && alias.Trim().Length > MaxAliasLength)
        {
            return $"El alias no puede exceder los {MaxAliasLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(firstName))
        {
            return "El nombre es obligatorio.";
        }

        if (firstName.Trim().Length > MaxFirstNameLength)
        {
            return $"El nombre no puede exceder los {MaxFirstNameLength} caracteres.";
        }

        if (!string.IsNullOrWhiteSpace(lastName) && lastName.Trim().Length > MaxLastNameLength)
        {
            return $"El apellido no puede exceder los {MaxLastNameLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            return "El correo electrónico es obligatorio.";
        }

        var trimmedEmail = email.Trim();
        if (trimmedEmail.Length > MaxEmailLength)
        {
            return $"El correo electrónico no puede exceder los {MaxEmailLength} caracteres.";
        }

        if (!EmailValidator.IsValid(trimmedEmail))
        {
            return "El correo electrónico debe tener un formato de correo electrónico válido.";
        }

        if (!string.IsNullOrWhiteSpace(avatar))
        {
            if (avatar.Trim().Length > MaxAvatarLength)
            {
                return $"El avatar no puede exceder los {MaxAvatarLength} caracteres.";
            }

            if (!UserAvatarValidator.IsValid(avatar))
            {
                return UserAvatarValidator.InvalidAvatarMessage;
            }
        }

        return null;
    }

    private string? ExtractSessionToken()
    {
        if (Request.Headers.TryGetValue("Authorization", out var authHeaders))
        {
            var authHeader = authHeaders.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(authHeader) &&
                authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return authHeader["Bearer ".Length..].Trim();
            }
        }

        if (Request.Headers.TryGetValue("X-Session-Token", out var sessionTokens))
        {
            return sessionTokens.FirstOrDefault()?.Trim();
        }

        return null;
    }
}
