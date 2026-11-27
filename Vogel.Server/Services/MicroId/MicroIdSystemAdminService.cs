using System.Net;
using System.Text.RegularExpressions;
using Vogel.Server.Models.MicroId;
using Vogel.Shared.DTOs;

namespace Vogel.Server.Services.MicroId;

/// <summary>
/// Implementación de <see cref="ISystemAdminProviderService"/> contra los endpoints /supsys/* de MicroID.
/// </summary>
public sealed class MicroIdSystemAdminService : ISystemAdminProviderService
{
    private const int MicroIdBaseSystemId = 1;
    private const string MicroIdBaseSystemAlias = "MICROID";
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

    private readonly IMicroIdApiClient _apiClient;
    private readonly ILogger<MicroIdSystemAdminService> _logger;

    public MicroIdSystemAdminService(
        IMicroIdApiClient apiClient,
        ILogger<MicroIdSystemAdminService> logger)
    {
        _apiClient = apiClient;
        _logger = logger;
    }

    public async Task<SystemAdminListResult> ListSystemsAsync(
        string token,
        string? status = null,
        bool? allowSelfRegistration = null,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new SystemAdminListResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var trimmedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (trimmedSearch is { Length: > MaxSearchLength })
        {
            return new SystemAdminListResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"El filtro de búsqueda no puede exceder los {MaxSearchLength} caracteres."));
        }

        var normalizedStatus = NormalizeStatusFilter(status);

        var request = new MicroIdListSystemRequest(
            Filter: new MicroIdListSystemFilter(
                Status: normalizedStatus,
                AllowSelfRegistration: allowSelfRegistration,
                Search: trimmedSearch));

        var result = await _apiClient.PostAsync<MicroIdListSystemRequest, MicroIdListSystemResponse>(
            "supsys/list",
            request,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapListError(result.Code, result.StatusCode);
            _logger.LogWarning(
                "Consulta administrativa de sistemas en MicroID (/supsys/list) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                statusCode,
                SanitizeForLog(result.Code));

            return new SystemAdminListResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var items = result.Data.Items
            .Select(MapToAdminItemDto)
            .ToList();

        var response = new SystemAdminListResponseDto
        {
            Items = items,
            Total = result.Data.Total >= items.Count ? result.Data.Total : items.Count
        };

        _logger.LogInformation(
            "Consulta administrativa de sistemas soportados exitosa ({Count} registros).",
            response.Items.Count);

        return new SystemAdminListResult(true, StatusCodes.Status200OK, response, null);
    }

    public async Task<SystemAdminDetailResult> GetSystemAsync(
        string token,
        int idSystem,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new SystemAdminDetailResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idSystem <= 0)
        {
            return new SystemAdminDetailResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del sistema debe ser mayor a 0."));
        }

        var result = await _apiClient.PostAsync<MicroIdGetSystemRequest, MicroIdSystemDetailResponse>(
            "supsys/get",
            new MicroIdGetSystemRequest(IdSystem: idSystem),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                result.Message,
                notFoundOnInactiveMaster: true);

            _logger.LogWarning(
                "Consulta individual de sistema {SystemId} en MicroID (/supsys/get) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idSystem,
                statusCode,
                SanitizeForLog(result.Code));

            return new SystemAdminDetailResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        return new SystemAdminDetailResult(
            true,
            StatusCodes.Status200OK,
            MapToAdminItemDto(result.Data),
            null);
    }

    public async Task<CreateSystemResult> CreateSystemAsync(
        string token,
        CreateSystemRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new CreateSystemResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var validationError = ValidateCreatePayload(request);
        if (validationError is not null || request is null)
        {
            return new CreateSystemResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, validationError ?? "Solicitud de creación de sistema inválida."));
        }

        var payload = new MicroIdCreateSystemRequest(
            Alias: request.Alias.Trim(),
            Name: request.Name.Trim(),
            AuthOptions: NormalizeAuthOptions(request.AuthOptions),
            AllowSelfRegistration: request.AllowSelfRegistration);

        var result = await _apiClient.PostAsync<MicroIdCreateSystemRequest, MicroIdCreateSystemResponse>(
            "supsys/create",
            payload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                result.Message,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Creación de sistema en MicroID (/supsys/create) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                statusCode,
                SanitizeForLog(result.Code));

            return new CreateSystemResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new CreateSystemResponseDto
        {
            IdSystem = result.Data.IdSystem,
            Alias = result.Data.Alias,
            Status = result.Data.Status,
            DateCreation = result.Data.DateCreation
        };

        _logger.LogInformation(
            "Sistema soportado {SystemId} ('{Alias}') creado exitosamente en MicroID.",
            response.IdSystem,
            SanitizeForLog(response.Alias));

        return new CreateSystemResult(true, StatusCodes.Status201Created, response, null);
    }

    public async Task<UpdateSystemResult> UpdateSystemAsync(
        string token,
        int idSystem,
        UpdateSystemRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UpdateSystemResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idSystem <= 0)
        {
            return new UpdateSystemResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del sistema debe ser mayor a 0."));
        }

        var validationError = ValidateUpdatePayload(request);
        if (validationError is not null || request is null)
        {
            return new UpdateSystemResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, validationError ?? "Solicitud de actualización de sistema inválida."));
        }

        var payload = new MicroIdUpdateSystemRequest(
            IdSystem: idSystem,
            Name: request.Name.Trim(),
            AuthOptions: NormalizeAuthOptions(request.AuthOptions),
            AllowSelfRegistration: request.AllowSelfRegistration);

        var result = await _apiClient.PostAsync<MicroIdUpdateSystemRequest, MicroIdUpdateSystemResponse>(
            "supsys/update",
            payload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                result.Message,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Actualización de sistema {SystemId} en MicroID (/supsys/update) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idSystem,
                statusCode,
                SanitizeForLog(result.Code));

            return new UpdateSystemResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new UpdateSystemResponseDto
        {
            IdSystem = result.Data.IdSystem,
            Updated = result.Data.Updated,
            DateModification = result.Data.DateModification
        };

        _logger.LogInformation(
            "Sistema soportado {SystemId} actualizado exitosamente en MicroID.",
            response.IdSystem);

        return new UpdateSystemResult(true, StatusCodes.Status200OK, response, null);
    }

    public async Task<DeactivateSystemResult> DeactivateSystemAsync(
        string token,
        int idSystem,
        DeactivateSystemRequestDto? request = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new DeactivateSystemResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idSystem <= 0)
        {
            return new DeactivateSystemResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del sistema debe ser mayor a 0."));
        }

        if (idSystem == MicroIdBaseSystemId)
        {
            _logger.LogWarning("Intento bloqueado de inactivar el sistema base MICROID (IdSystem = 1).");
            return new DeactivateSystemResult(
                false,
                StatusCodes.Status422UnprocessableEntity,
                null,
                new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "No está permitido inactivar el sistema base MICROID."));
        }

        var trimmedDescription = string.IsNullOrWhiteSpace(request?.DelDescription)
            ? null
            : request.DelDescription.Trim();

        if (trimmedDescription is { Length: > MaxDelDescriptionLength })
        {
            return new DeactivateSystemResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"El motivo de inactivación no puede exceder los {MaxDelDescriptionLength} caracteres."));
        }

        var detailCheck = await GetSystemAsync(token, idSystem, cancellationToken);
        if (!detailCheck.Success || detailCheck.Data is null)
        {
            var checkStatus = detailCheck.StatusCode == StatusCodes.Status404NotFound
                ? StatusCodes.Status422UnprocessableEntity
                : detailCheck.StatusCode;
            var checkMessage = detailCheck.StatusCode == StatusCodes.Status404NotFound
                ? "El sistema solicitado no existe o ya se encuentra inactivo."
                : detailCheck.Error?.Message ?? "No fue posible validar el estado del sistema.";

            return new DeactivateSystemResult(
                false,
                checkStatus,
                null,
                new BackendErrorDto(checkStatus, checkMessage));
        }

        if (string.Equals(detailCheck.Data.Alias, MicroIdBaseSystemAlias, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Intento bloqueado de inactivar el sistema con alias protegido MICROID ({SystemId}).", idSystem);
            return new DeactivateSystemResult(
                false,
                StatusCodes.Status422UnprocessableEntity,
                null,
                new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "No está permitido inactivar el sistema base MICROID."));
        }

        var payload = new MicroIdDeleteSystemRequest(
            IdSystem: idSystem,
            DelDescription: trimmedDescription);

        var result = await _apiClient.PostAsync<MicroIdDeleteSystemRequest, MicroIdDeleteSystemResponse>(
            "supsys/delete",
            payload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                result.Message,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Inactivación de sistema {SystemId} en MicroID (/supsys/delete) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idSystem,
                statusCode,
                SanitizeForLog(result.Code));

            return new DeactivateSystemResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new DeactivateSystemResponseDto
        {
            IdSystem = result.Data.IdSystem,
            Status = result.Data.Status,
            CascadedUsers = result.Data.CascadedUsers,
            CascadedUserRoles = result.Data.CascadedUserRoles
        };

        _logger.LogInformation(
            "Sistema soportado {SystemId} inactivado exitosamente en MicroID (usuarios trasladados: {CascadedUsers}, roles: {CascadedUserRoles}).",
            response.IdSystem,
            response.CascadedUsers,
            response.CascadedUserRoles);

        return new DeactivateSystemResult(true, StatusCodes.Status200OK, response, null);
    }

    public async Task<ReactivateSystemResult> ReactivateSystemAsync(
        string token,
        int idSystem,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new ReactivateSystemResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idSystem <= 0)
        {
            return new ReactivateSystemResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del sistema debe ser mayor a 0."));
        }

        var payload = new MicroIdReactivateSystemRequest(IdSystem: idSystem);

        var result = await _apiClient.PostAsync<MicroIdReactivateSystemRequest, MicroIdReactivateSystemResponse>(
            "supsys/reactivate",
            payload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                result.Message,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Reactivación de sistema {SystemId} en MicroID (/supsys/reactivate) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idSystem,
                statusCode,
                SanitizeForLog(result.Code));

            return new ReactivateSystemResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new ReactivateSystemResponseDto
        {
            IdSystem = result.Data.IdSystem,
            Status = result.Data.Status,
            DateModification = result.Data.DateModification
        };

        _logger.LogInformation(
            "Sistema soportado {SystemId} reactivado exitosamente en MicroID.",
            response.IdSystem);

        return new ReactivateSystemResult(true, StatusCodes.Status200OK, response, null);
    }

    private static SystemAdminItemDto MapToAdminItemDto(MicroIdSystemDetailResponse item)
    {
        return new SystemAdminItemDto
        {
            IdSystem = item.IdSystem,
            Alias = item.Alias,
            Name = item.Name,
            AuthOptions = item.AuthOptions?.ToList() ?? new List<string>(),
            AllowSelfRegistration = item.AllowSelfRegistration,
            Status = item.Status,
            DateCreation = item.DateCreation,
            UserCreation = item.UserCreation,
            DateModification = item.DateModification,
            UserModification = item.UserModification
        };
    }

    private static List<string> NormalizeAuthOptions(IEnumerable<string> authOptions)
    {
        var list = new List<string>();
        foreach (var opt in authOptions)
        {
            var trimmed = opt?.Trim() ?? string.Empty;
            if (string.Equals(trimmed, "self", StringComparison.OrdinalIgnoreCase))
            {
                list.Add("self");
            }
            else if (string.Equals(trimmed, "LDAP", StringComparison.OrdinalIgnoreCase))
            {
                list.Add("LDAP");
            }
            else if (string.Equals(trimmed, "OIDC", StringComparison.OrdinalIgnoreCase))
            {
                list.Add("OIDC");
            }
        }

        return list.Distinct(StringComparer.Ordinal).ToList();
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

    private static string? NormalizeStatusFilter(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return null;
        }

        var trimmed = status.Trim().ToUpperInvariant();
        return trimmed is "A" or "I" ? trimmed : null;
    }

    private static (int StatusCode, string Message) MapListError(string code, HttpStatusCode httpStatus)
    {
        return code switch
        {
            MicroIdResponseCodes.AuthFailed =>
                (StatusCodes.Status401Unauthorized, "Sesión inválida o expirada."),
            MicroIdResponseCodes.InactiveMaster or MicroIdResponseCodes.SystemMismatch or MicroIdResponseCodes.EmptyEffectiveList =>
                (StatusCodes.Status403Forbidden, "Acceso denegado al catálogo de sistemas soportados."),
            MicroIdResponseCodes.IdpCommunication or MicroIdResponseCodes.InternalServer =>
                (StatusCodes.Status502BadGateway, "Error de comunicación con el servicio de identidad."),
            _ => ((int)httpStatus >= 400 && (int)httpStatus < 500
                ? (int)httpStatus
                : StatusCodes.Status502BadGateway,
                "Error al consultar los sistemas soportados.")
        };
    }

    private static (int StatusCode, string Message) MapOperationError(
        string code,
        HttpStatusCode httpStatus,
        string rawMessage,
        bool notFoundOnInactiveMaster)
    {
        var isDuplicateAlias = !string.IsNullOrWhiteSpace(rawMessage) &&
                               rawMessage.Contains("alias", StringComparison.OrdinalIgnoreCase) &&
                               rawMessage.Contains("registrado", StringComparison.OrdinalIgnoreCase);

        if (isDuplicateAlias)
        {
            return (StatusCodes.Status422UnprocessableEntity, "Ya existe un sistema soportado registrado con el alias especificado.");
        }

        return code switch
        {
            MicroIdResponseCodes.AuthFailed =>
                (StatusCodes.Status401Unauthorized, "Sesión inválida o expirada."),
            MicroIdResponseCodes.InvalidPayload =>
                (StatusCodes.Status400BadRequest, "Los datos enviados para el sistema soportado no son válidos."),
            MicroIdResponseCodes.InactiveMaster =>
                (notFoundOnInactiveMaster ? StatusCodes.Status404NotFound : StatusCodes.Status422UnprocessableEntity,
                    "El sistema soportado solicitado no existe o se encuentra inactivo."),
            MicroIdResponseCodes.SystemMismatch =>
                (StatusCodes.Status422UnprocessableEntity, "La operación solicitada no cumple las reglas de integridad del sistema."),
            MicroIdResponseCodes.IdpCommunication or MicroIdResponseCodes.InternalServer =>
                (StatusCodes.Status502BadGateway, "Error de comunicación con el servicio de identidad."),
            _ => ((int)httpStatus >= 400 && (int)httpStatus < 500
                ? (int)httpStatus
                : StatusCodes.Status502BadGateway,
                "No fue posible completar la operación sobre el sistema soportado.")
        };
    }

    private static string SanitizeForLog(string? value)
    {
        return string.IsNullOrEmpty(value)
            ? string.Empty
            : value.Replace("\r", string.Empty, StringComparison.Ordinal)
                   .Replace("\n", string.Empty, StringComparison.Ordinal);
    }
}
