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

    private const int MaxCodenameLength = 100;
    private const int MaxNameLength = 150;
    private const int MaxDescriptionLength = 300;
    private const int MaxSearchLength = 150;
    private const int MaxDelDescriptionLength = 500;

    private readonly IRoleAdminProviderService _roleAdminProvider;
    private readonly IPrivilegeAuthorizationService _privilegeAuthorization;
    private readonly ILogger<RolesController> _logger;

    public RolesController(
        IRoleAdminProviderService roleAdminProvider,
        IPrivilegeAuthorizationService privilegeAuthorization,
        ILogger<RolesController> logger)
    {
        _roleAdminProvider = roleAdminProvider;
        _privilegeAuthorization = privilegeAuthorization;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? status = null,
        [FromQuery] string? search = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a GET /api/roles rechazada: token de sesión no proporcionado.");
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

        var result = await _roleAdminProvider.ListRolesAsync(token, status, search, HttpContext.RequestAborted);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al consultar los roles del sistema."));
        }

        return Ok(result.Data);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a GET /api/roles/{RoleId} rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Read);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        var result = await _roleAdminProvider.GetRoleAsync(token, id, HttpContext.RequestAborted);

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
    public async Task<IActionResult> Create([FromBody] CreateRoleRequestDto? request)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a POST /api/roles rechazada: token de sesión no proporcionado.");
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Create);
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

        var result = await _roleAdminProvider.CreateRoleAsync(token, request, HttpContext.RequestAborted);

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
    public async Task<IActionResult> Update(int id, [FromBody] UpdateRoleRequestDto? request)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a PUT /api/roles/{RoleId} rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Modify);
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

        var result = await _roleAdminProvider.UpdateRoleAsync(token, id, request, HttpContext.RequestAborted);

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
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DeactivateRoleRequestDto? request = null)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a DELETE /api/roles/{RoleId} rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Delete);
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

        var result = await _roleAdminProvider.DeactivateRoleAsync(token, id, request, HttpContext.RequestAborted);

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
    public async Task<IActionResult> Reactivate(int id)
    {
        var token = ExtractSessionToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Solicitud a POST /api/roles/{RoleId}/reactivate rechazada: token de sesión no proporcionado.", id);
            return Unauthorized(new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var authFailure = await AuthorizeModuleActionAsync(token, PrivilegeAction.Create);
        if (authFailure is not null)
        {
            return authFailure;
        }

        if (id <= 0)
        {
            return BadRequest(new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        var result = await _roleAdminProvider.ReactivateRoleAsync(token, id, HttpContext.RequestAborted);

        if (!result.Success || result.Data is null)
        {
            return StatusCode(
                result.StatusCode,
                result.Error ?? new BackendErrorDto(result.StatusCode, "Error al reactivar el rol."));
        }

        return Ok(result.Data);
    }

    private async Task<IActionResult?> AuthorizeModuleActionAsync(string token, PrivilegeAction requiredAction)
    {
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

    private static string? ValidateRolePayload(
        string? codename,
        string? name,
        string? description)
    {
        if (string.IsNullOrWhiteSpace(codename))
        {
            return "El campo codename es obligatorio.";
        }

        if (codename.Trim().Length > MaxCodenameLength)
        {
            return $"El campo codename no puede exceder los {MaxCodenameLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return "El campo name es obligatorio.";
        }

        if (name.Trim().Length > MaxNameLength)
        {
            return $"El campo name no puede exceder los {MaxNameLength} caracteres.";
        }

        if (!string.IsNullOrWhiteSpace(description) && description.Trim().Length > MaxDescriptionLength)
        {
            return $"El campo description no puede exceder los {MaxDescriptionLength} caracteres.";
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
