using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Vogel.Server.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;

namespace Vogel.Server.Controllers;

/// <summary>
/// Controlador BFF agnóstico al proveedor para la administración de roles del sistema configurado.
/// Autoriza cada operación mediante <see cref="IPrivilegeAuthorizationService"/> resolviendo el privilegio
/// por la ruta/acción del módulo (/admsec/role).
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Route("api/v1/[controller]")]
public class RolesController : ControllerBase
{
    private const string ModuleAction = "/admsec/role";
    private const string PrivilegeModuleAction = "/admsec/priv";

    private const int MaxCodenameLength = 100;
    private const int MaxNameLength = 150;
    private const int MaxDescriptionLength = 300;
    private const int MaxSearchLength = 150;
    private const int MaxDelDescriptionLength = 500;

    private readonly IRoleAdminProviderService _roleAdminProvider;
    private readonly ISystemAdminAuthorizationService _systemAdminAuthorization;
    private readonly IPrivilegeAuthorizationService _privilegeAuthorization;
    private readonly ILogger<RolesController> _logger;

    public RolesController(
        IRoleAdminProviderService roleAdminProvider,
        ISystemAdminAuthorizationService systemAdminAuthorization,
        IPrivilegeAuthorizationService privilegeAuthorization,
        ILogger<RolesController> logger)
    {
        _roleAdminProvider = roleAdminProvider;
        _systemAdminAuthorization = systemAdminAuthorization;
        _privilegeAuthorization = privilegeAuthorization;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        [FromQuery] int? idSystem = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a GET /api/roles rechazada: token de sesión no proporcionado.");
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var (targetSystemId, authFailure) = await AuthorizeModuleActionAsync(token, PrivilegeAction.Read, idSystem);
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

        var result = await _roleAdminProvider.ListRolesAsync(token, status, search, HttpContext.RequestAborted, targetSystemId);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al consultar los roles del sistema."));
        }

        return Ok(result.Data);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id, [FromQuery] int? idSystem = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a GET /api/roles/{RoleId} rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var (targetSystemId, authFailure) = await AuthorizeModuleActionAsync(token, PrivilegeAction.Read, idSystem);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        var result = await _roleAdminProvider.GetRoleAsync(token, id, HttpContext.RequestAborted, targetSystemId);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al consultar el detalle del rol."));
        }

        return Ok(result.Data);
    }

    [HttpPost]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> Create(
        [FromBody] CreateRoleRequestDto? request,
        [FromQuery] int? idSystem = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a POST /api/roles rechazada: token de sesión no proporcionado.");
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var (targetSystemId, authFailure) = await AuthorizeModuleActionAsync(
            token,
            PrivilegeAction.Create,
            request?.IdSystem ?? idSystem);
        if (authFailure is not null)
        {
            return authFailure;
        }

        var validationError = ValidateRolePayload(
            request?.Codename,
            request?.Name,
            request?.Description);

        if (validationError is not null || request is null)
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                validationError ?? "Los datos del rol son obligatorios."));
        }

        var result = await _roleAdminProvider.CreateRoleAsync(token, request, HttpContext.RequestAborted, targetSystemId);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al crear el rol."));
        }

        return StatusCode(StatusCodes.Status201Created, result.Data);
    }

    [HttpPut("{id:int}")]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> Update(
        int id,
        [FromBody] UpdateRoleRequestDto? request,
        [FromQuery] int? idSystem = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a PUT /api/roles/{RoleId} rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var (targetSystemId, authFailure) = await AuthorizeModuleActionAsync(token, PrivilegeAction.Modify, idSystem);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        var validationError = ValidateRolePayload(
            request?.Codename,
            request?.Name,
            request?.Description);

        if (validationError is not null || request is null)
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                validationError ?? "Los datos del rol son obligatorios."));
        }

        var result = await _roleAdminProvider.UpdateRoleAsync(token, id, request, HttpContext.RequestAborted, targetSystemId);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al actualizar el rol."));
        }

        return Ok(result.Data);
    }

    [HttpDelete("{id:int}")]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> Deactivate(
        int id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DeactivateRoleRequestDto? request = null,
        [FromQuery] int? idSystem = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a DELETE /api/roles/{RoleId} rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var (targetSystemId, authFailure) = await AuthorizeModuleActionAsync(token, PrivilegeAction.Delete, idSystem);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        if (request?.DelDescription is { Length: > MaxDelDescriptionLength })
        {
            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                $"El motivo de inactivación no puede exceder los {MaxDelDescriptionLength} caracteres."));
        }

        var result = await _roleAdminProvider.DeactivateRoleAsync(token, id, request, HttpContext.RequestAborted, targetSystemId);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al inactivar el rol."));
        }

        return Ok(result.Data);
    }

    [HttpPost("{id:int}/reactivate")]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> Reactivate(int id, [FromQuery] int? idSystem = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a POST /api/roles/{RoleId}/reactivate rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var (targetSystemId, authFailure) = await AuthorizeModuleActionAsync(token, PrivilegeAction.Create, idSystem);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        var result = await _roleAdminProvider.ReactivateRoleAsync(token, id, HttpContext.RequestAborted, targetSystemId);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al reactivar el rol."));
        }

        return Ok(result.Data);
    }

    [HttpGet("{id:int}/privileges")]
    public async Task<IActionResult> GetPrivileges(int id, [FromQuery] int? idSystem = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a GET /api/roles/{RoleId}/privileges rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var (targetSystemId, authFailure) = await AuthorizeModuleActionAsync(token, PrivilegeAction.Modify, idSystem);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        var result = await _roleAdminProvider.GetRolePrivilegesTreeAsync(token, id, HttpContext.RequestAborted, targetSystemId);
        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al consultar los privilegios del rol."));
        }

        return Ok(result.Data);
    }

    [HttpPut("{id:int}/privileges")]
    [EnableRateLimiting("AdminMutation")]
    public async Task<IActionResult> SyncPrivileges(
        int id,
        [FromBody] SyncRolePrivilegesRequestDto? request,
        [FromQuery] int? idSystem = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a PUT /api/roles/{RoleId}/privileges rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var (targetSystemId, authFailure) = await AuthorizeModuleActionAsync(token, PrivilegeAction.Modify, idSystem);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        if (request is null || !ModelState.IsValid)
        {
            var firstError = ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));

            return BadRequest(new BackendErrorDto(
                StatusCodes.Status400BadRequest,
                firstError ?? "La solicitud de sincronización de privilegios no es válida."));
        }

        if (request.ReparentChanges is { Count: > 0 } || request.SortOrderChanges is { Count: > 0 })
        {
            var privAuthResult = await _privilegeAuthorization.AuthorizeByActionAsync(
                token,
                PrivilegeModuleAction,
                PrivilegeAction.Modify,
                HttpContext.RequestAborted);

            if (!privAuthResult.IsAuthorized)
            {
                _logger.LogWarning(
                    "Intento de reasignar jerarquía u orden de privilegios (ReparentChanges/SortOrderChanges) en PUT /api/roles/{RoleId}/privileges denegado: falta permiso Modify sobre {PrivModule}.",
                    id,
                    PrivilegeModuleAction);

                return StatusCode(
                    privAuthResult.StatusCode,
                    privAuthResult.Error ?? new BackendErrorDto(
                        privAuthResult.StatusCode,
                        "No cuenta con permiso de edición sobre Privilegios para reorganizar la jerarquía o el orden."));
            }
        }

        var result = await _roleAdminProvider.SyncRolePrivilegesAsync(token, id, request, HttpContext.RequestAborted, targetSystemId);
        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al actualizar los privilegios del rol."));
        }

        return Ok(result.Data);
    }

    private async Task<(int? TargetSystemId, IActionResult? Failure)> AuthorizeModuleActionAsync(
        string token,
        PrivilegeAction requiredAction,
        int? requestedSystemId = null)
    {
        var targetResolution = await _systemAdminAuthorization.AuthorizeAndResolveTargetSystemAsync(
            token,
            requestedSystemId,
            HttpContext.RequestAborted);

        if (!targetResolution.IsAuthorized)
        {
            return (null, StatusCode(
                targetResolution.StatusCode,
                targetResolution.Error ?? new BackendErrorDto(
                    targetResolution.StatusCode,
                    "Acceso restringido exclusivamente a administradores del sistema.")));
        }

        var authResult = await _privilegeAuthorization.AuthorizeByActionAsync(
            token,
            ModuleAction,
            requiredAction,
            HttpContext.RequestAborted);

        if (!authResult.IsAuthorized)
        {
            return (null, StatusCode(
                authResult.StatusCode,
                authResult.Error ?? new BackendErrorDto(
                    authResult.StatusCode,
                    "No cuenta con permisos suficientes para realizar esta operación.")));
        }

        return (targetResolution.TargetSystemId, null);
    }

    private static string? ValidateRolePayload(
        string? codename,
        string? name,
        string? description)
    {
        if (string.IsNullOrWhiteSpace(codename))
        {
            return "El código es obligatorio.";
        }

        if (codename.Trim().Length > MaxCodenameLength)
        {
            return $"El código no puede exceder los {MaxCodenameLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return "El nombre es obligatorio.";
        }

        if (name.Trim().Length > MaxNameLength)
        {
            return $"El nombre no puede exceder los {MaxNameLength} caracteres.";
        }

        if (!string.IsNullOrWhiteSpace(description) && description.Trim().Length > MaxDescriptionLength)
        {
            return $"La descripción no puede exceder los {MaxDescriptionLength} caracteres.";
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
