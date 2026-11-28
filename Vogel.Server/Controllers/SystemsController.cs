using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Vogel.Server.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;

namespace Vogel.Server.Controllers;

/// <summary>
/// Controlador BFF agnóstico al proveedor para la administración de sistemas soportados (supported_system).
/// Impone doble barrera obligatoria en cada acción:
/// 1) Condición exclusiva de administrador del sistema base MICROID (<see cref="ISystemAdminAuthorizationService"/>).
/// 2) Permiso granular RBAC sobre la acción del módulo /admsec/system (<see cref="IPrivilegeAuthorizationService"/>).
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Route("api/v1/[controller]")]
public class SystemsController : ControllerBase
{
    private const string ModuleAction = "/admsec/system";
    private const int MicroIdBaseSystemId = 1;
    private const int MaxAliasLength = 50;
    private const int MaxNameLength = 150;
    private const int MaxSearchLength = 150;
    private const int MaxDelDescriptionLength = 500;

    private static readonly Regex AliasRegex = new(@"^[a-zA-Z0-9_-]+$", RegexOptions.Compiled);
    private static readonly HashSet<string> AllowedAuthMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "self",
        "LDAP",
        "OIDC"
    };

    private readonly ISystemAdminProviderService _systemAdminProvider;
    private readonly ISystemAdminAuthorizationService _systemAdminAuthorization;
    private readonly IPrivilegeAuthorizationService _privilegeAuthorization;
    private readonly ILogger<SystemsController> _logger;

    public SystemsController(
        ISystemAdminProviderService systemAdminProvider,
        ISystemAdminAuthorizationService systemAdminAuthorization,
        IPrivilegeAuthorizationService privilegeAuthorization,
        ILogger<SystemsController> logger)
    {
        _systemAdminProvider = systemAdminProvider;
        _systemAdminAuthorization = systemAdminAuthorization;
        _privilegeAuthorization = privilegeAuthorization;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? status = null,
        [FromQuery] bool? allowSelfRegistration = null,
        [FromQuery] string? search = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a GET /api/systems rechazada: token de sesión no proporcionado.");
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeSystemAdminAndModuleActionAsync(token, PrivilegeAction.Read);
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

        var result = await _systemAdminProvider.ListSystemsAsync(
            token,
            status,
            allowSelfRegistration,
            search,
            HttpContext.RequestAborted);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al consultar los sistemas soportados."));
        }

        return Ok(result.Data);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a GET /api/systems/{SystemId} rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeSystemAdminAndModuleActionAsync(token, PrivilegeAction.Read);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del sistema debe ser mayor a 0."));
        }

        var result = await _systemAdminProvider.GetSystemAsync(token, id, HttpContext.RequestAborted);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al consultar el detalle del sistema."));
        }

        return Ok(result.Data);
    }

    [HttpPost]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> Create([FromBody] CreateSystemRequestDto? request)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a POST /api/systems rechazada: token de sesión no proporcionado.");
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeSystemAdminAndModuleActionAsync(token, PrivilegeAction.Create);
        if (authFailure is not null)
        {
            return authFailure;
        }

        var validationError = ValidateCreatePayload(request);
        if (validationError is not null || request is null)
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                validationError ?? "Los datos del sistema son obligatorios."));
        }

        var result = await _systemAdminProvider.CreateSystemAsync(token, request, HttpContext.RequestAborted);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al crear el sistema soportado."));
        }

        return StatusCode(StatusCodes.Status201Created, result.Data);
    }

    [HttpPut("{id:int}")]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateSystemRequestDto? request)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a PUT /api/systems/{SystemId} rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeSystemAdminAndModuleActionAsync(token, PrivilegeAction.Modify);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del sistema debe ser mayor a 0."));
        }

        var validationError = ValidateUpdatePayload(request);
        if (validationError is not null || request is null)
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                validationError ?? "Los datos del sistema son obligatorios."));
        }

        var result = await _systemAdminProvider.UpdateSystemAsync(token, id, request, HttpContext.RequestAborted);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al actualizar el sistema soportado."));
        }

        return Ok(result.Data);
    }

    [HttpDelete("{id:int}")]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> Deactivate(
        int id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DeactivateSystemRequestDto? request = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a DELETE /api/systems/{SystemId} rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeSystemAdminAndModuleActionAsync(token, PrivilegeAction.Delete);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del sistema debe ser mayor a 0."));
        }

        if (id == MicroIdBaseSystemId)
        {
            return UnprocessableEntity(new BackendErrorDto(
                StatusCodes.Status422UnprocessableEntity,
                "No está permitido inactivar el sistema base MICROID."));
        }

        if (request?.DelDescription is { Length: > MaxDelDescriptionLength })
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                $"El motivo de inactivación no puede exceder los {MaxDelDescriptionLength} caracteres."));
        }

        var result = await _systemAdminProvider.DeactivateSystemAsync(token, id, request, HttpContext.RequestAborted);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al inactivar el sistema soportado."));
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
            _logger.LogWarning("Solicitud a POST /api/systems/{SystemId}/reactivate rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeSystemAdminAndModuleActionAsync(token, PrivilegeAction.Create);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del sistema debe ser mayor a 0."));
        }

        var result = await _systemAdminProvider.ReactivateSystemAsync(token, id, HttpContext.RequestAborted);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al reactivar el sistema soportado."));
        }

        return Ok(result.Data);
    }

    private async Task<IActionResult?> AuthorizeSystemAdminAndModuleActionAsync(
        string token,
        PrivilegeAction requiredAction)
    {
        var sysAdminResult = await _systemAdminAuthorization.AuthorizeMicroIdSystemAdminAsync(
            token,
            HttpContext.RequestAborted);

        if (!sysAdminResult.IsAuthorized)
        {
            return StatusCode(
                sysAdminResult.StatusCode,
                sysAdminResult.Error ?? new BackendErrorDto(
                    sysAdminResult.StatusCode,
                    "Acceso restringido exclusivamente a administradores del sistema MicroID."));
        }

        var privResult = await _privilegeAuthorization.AuthorizeByActionAsync(
            token,
            ModuleAction,
            requiredAction,
            HttpContext.RequestAborted);

        if (!privResult.IsAuthorized)
        {
            return StatusCode(
                privResult.StatusCode,
                privResult.Error ?? new BackendErrorDto(
                    privResult.StatusCode,
                    "No cuenta con permisos suficientes para realizar esta operación."));
        }

        return null;
    }

    private static string? ValidateCreatePayload(CreateSystemRequestDto? request)
    {
        if (request is null)
        {
            return "Los datos del sistema son obligatorios.";
        }

        if (string.IsNullOrWhiteSpace(request.Alias))
        {
            return "El campo alias es obligatorio.";
        }

        var alias = request.Alias.Trim();
        if (alias.Length > MaxAliasLength)
        {
            return $"El campo alias no puede exceder los {MaxAliasLength} caracteres.";
        }

        if (!AliasRegex.IsMatch(alias))
        {
            return "El campo alias solo puede contener caracteres alfanuméricos, guiones y guiones bajos.";
        }

        return ValidateCommonFields(request.Name, request.AuthOptions);
    }

    private static string? ValidateUpdatePayload(UpdateSystemRequestDto? request)
    {
        if (request is null)
        {
            return "Los datos del sistema son obligatorios.";
        }

        return ValidateCommonFields(request.Name, request.AuthOptions);
    }

    private static string? ValidateCommonFields(string? name, IReadOnlyCollection<string>? authOptions)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "El campo name es obligatorio.";
        }

        if (name.Trim().Length > MaxNameLength)
        {
            return $"El campo name no puede exceder los {MaxNameLength} caracteres.";
        }

        if (authOptions is null || authOptions.Count == 0)
        {
            return "Debe seleccionar al menos una opción de autenticación ('self', 'LDAP', 'OIDC').";
        }

        foreach (var opt in authOptions)
        {
            var trimmed = opt?.Trim() ?? string.Empty;
            if (!AllowedAuthMethods.Contains(trimmed))
            {
                return "Las opciones de autenticación permitidas son únicamente 'self', 'LDAP' y 'OIDC'.";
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
