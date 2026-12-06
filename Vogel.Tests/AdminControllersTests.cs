using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Vogel.Server.Controllers;
using Vogel.Server.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;

namespace Vogel.Tests;

/// <summary>
/// Pruebas unitarias para SystemsController, RolesController y UsersController (Fase 8 - T8.1).
/// Valida 401 sin token, 403 no-admin MicroID en SystemsController, 403 RBAC por ruta/acción,
/// 400/422 de validación y 200/201 en los 6 endpoints CRUD, incluyendo Reactivate exigiendo Create.
/// </summary>
public class AdminControllersTests
{
    // =========================================================================
    // SystemsController
    // =========================================================================

    [Fact]
    public async Task SystemsController_WithoutToken_ShouldReturn401AcrossAllSixEndpoints()
    {
        var provider = new StubSystemProvider();
        var sysAdminAuth = new StubSystemAdminAuth();
        var privAuth = new StubPrivilegeAuth();
        var controller = CreateSystemsController(provider, sysAdminAuth, privAuth, bearerToken: null);

        Assert.IsType<UnauthorizedObjectResult>(await controller.List());
        Assert.IsType<UnauthorizedObjectResult>(await controller.GetById(2));
        Assert.IsType<UnauthorizedObjectResult>(await controller.Create(ValidCreateSystem()));
        Assert.IsType<UnauthorizedObjectResult>(await controller.Update(2, ValidUpdateSystem()));
        Assert.IsType<UnauthorizedObjectResult>(await controller.Deactivate(2));
        Assert.IsType<UnauthorizedObjectResult>(await controller.Reactivate(2));

        Assert.Equal(0, provider.TotalCalls);
        Assert.Equal(0, sysAdminAuth.Calls);
        Assert.Equal(0, privAuth.Calls);
    }

    [Fact]
    public async Task SystemsController_WhenNotMicroIdSystemAdmin_ShouldReturn403AcrossAllSixEndpointsEvenIfRbacGranted()
    {
        var provider = new StubSystemProvider();
        var sysAdminAuth = StubSystemAdminAuth.DenyForbidden();
        var privAuth = new StubPrivilegeAuth(); // RBAC permitiría todo, pero la barrera Admin MicroID bloquea antes
        var controller = CreateSystemsController(provider, sysAdminAuth, privAuth);

        AssertStatus(403, await controller.List());
        AssertStatus(403, await controller.GetById(2));
        AssertStatus(403, await controller.Create(ValidCreateSystem()));
        AssertStatus(403, await controller.Update(2, ValidUpdateSystem()));
        AssertStatus(403, await controller.Deactivate(2));
        AssertStatus(403, await controller.Reactivate(2));

        Assert.Equal(6, sysAdminAuth.Calls);
        Assert.Equal(0, privAuth.Calls);
        Assert.Equal(0, provider.TotalCalls);
    }

    [Fact]
    public async Task SystemsController_WhenSystemAdminButMissingRbacPermission_ShouldReturn403AndCheckModuleAction()
    {
        var provider = new StubSystemProvider();
        var sysAdminAuth = new StubSystemAdminAuth();
        var privAuth = StubPrivilegeAuth.DenyForbidden();
        var controller = CreateSystemsController(provider, sysAdminAuth, privAuth);

        AssertStatus(403, await controller.List());
        Assert.Equal("/admsec/system", privAuth.LastModuleAction);
        Assert.Equal(PrivilegeAction.Read, privAuth.LastAction);

        AssertStatus(403, await controller.Create(ValidCreateSystem()));
        Assert.Equal(PrivilegeAction.Create, privAuth.LastAction);

        AssertStatus(403, await controller.Update(2, ValidUpdateSystem()));
        Assert.Equal(PrivilegeAction.Modify, privAuth.LastAction);

        AssertStatus(403, await controller.Deactivate(2));
        Assert.Equal(PrivilegeAction.Delete, privAuth.LastAction);

        AssertStatus(403, await controller.Reactivate(2));
        Assert.Equal(PrivilegeAction.Create, privAuth.LastAction);

        Assert.Equal(0, provider.TotalCalls);
    }

    [Fact]
    public async Task SystemsController_DeactivateBaseMicroIdSystem_ShouldReturn422WithoutCallingProvider()
    {
        var provider = new StubSystemProvider();
        var controller = CreateSystemsController(provider, new StubSystemAdminAuth(), new StubPrivilegeAuth());

        var result = await controller.Deactivate(1);

        var unprocessable = Assert.IsType<UnprocessableEntityObjectResult>(result);
        var err = Assert.IsType<BackendErrorDto>(unprocessable.Value);
        Assert.Equal(422, err.Status);
        Assert.Equal(0, provider.TotalCalls);
    }

    [Fact]
    public async Task SystemsController_InvalidPayloadsAndIds_ShouldReturn400WithoutCallingProvider()
    {
        var provider = new StubSystemProvider();
        var controller = CreateSystemsController(provider, new StubSystemAdminAuth(), new StubPrivilegeAuth());

        Assert.IsType<BadRequestObjectResult>(await controller.GetById(0));
        Assert.IsType<BadRequestObjectResult>(await controller.Create(new CreateSystemRequestDto { Alias = "bad alias!", Name = "Test", AuthOptions = ["self"] }));
        Assert.IsType<BadRequestObjectResult>(await controller.Create(new CreateSystemRequestDto { Alias = "VALID", Name = "Test", AuthOptions = ["INVALID"] }));
        Assert.IsType<BadRequestObjectResult>(await controller.Update(0, ValidUpdateSystem()));
        Assert.IsType<BadRequestObjectResult>(await controller.Reactivate(-1));

        Assert.Equal(0, provider.TotalCalls);
    }

    [Fact]
    public async Task SystemsController_HappyPathAllSixEndpoints_ShouldReturn200And201()
    {
        var provider = new StubSystemProvider();
        var controller = CreateSystemsController(provider, new StubSystemAdminAuth(), new StubPrivilegeAuth());

        Assert.IsType<OkObjectResult>(await controller.List("A", true, "portal"));
        Assert.IsType<OkObjectResult>(await controller.GetById(2));
        var created = Assert.IsType<ObjectResult>(await controller.Create(ValidCreateSystem()));
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        Assert.IsType<OkObjectResult>(await controller.Update(2, ValidUpdateSystem()));
        Assert.IsType<OkObjectResult>(await controller.Deactivate(2, new DeactivateSystemRequestDto { DelDescription = "Fin ciclo" }));
        Assert.IsType<OkObjectResult>(await controller.Reactivate(2));

        Assert.Equal(6, provider.TotalCalls);
    }

    // =========================================================================
    // RolesController
    // =========================================================================

    [Fact]
    public async Task RolesController_WithoutToken_ShouldReturn401AcrossAllSixEndpoints()
    {
        var provider = new StubRoleProvider();
        var privAuth = new StubPrivilegeAuth();
        var controller = CreateRolesController(provider, privAuth, bearerToken: null);

        Assert.IsType<UnauthorizedObjectResult>(await controller.List());
        Assert.IsType<UnauthorizedObjectResult>(await controller.GetById(2));
        Assert.IsType<UnauthorizedObjectResult>(await controller.Create(ValidCreateRole()));
        Assert.IsType<UnauthorizedObjectResult>(await controller.Update(2, ValidUpdateRole()));
        Assert.IsType<UnauthorizedObjectResult>(await controller.Deactivate(2));
        Assert.IsType<UnauthorizedObjectResult>(await controller.Reactivate(2));

        Assert.Equal(0, provider.TotalCalls);
    }

    [Fact]
    public async Task RolesController_WhenRbacDenied_ShouldReturn403AndEnforceActionMatrix()
    {
        var provider = new StubRoleProvider();
        var privAuth = StubPrivilegeAuth.DenyForbidden();
        var controller = CreateRolesController(provider, privAuth);

        AssertStatus(403, await controller.List());
        Assert.Equal("/admsec/role", privAuth.LastModuleAction);
        Assert.Equal(PrivilegeAction.Read, privAuth.LastAction);

        AssertStatus(403, await controller.GetById(2));
        Assert.Equal(PrivilegeAction.Read, privAuth.LastAction);

        AssertStatus(403, await controller.Create(ValidCreateRole()));
        Assert.Equal(PrivilegeAction.Create, privAuth.LastAction);

        AssertStatus(403, await controller.Update(2, ValidUpdateRole()));
        Assert.Equal(PrivilegeAction.Modify, privAuth.LastAction);

        AssertStatus(403, await controller.Deactivate(2));
        Assert.Equal(PrivilegeAction.Delete, privAuth.LastAction);

        AssertStatus(403, await controller.Reactivate(2));
        Assert.Equal(PrivilegeAction.Create, privAuth.LastAction);

        Assert.Equal(0, provider.TotalCalls);
    }

    [Fact]
    public async Task RolesController_ValidationAndHappyPath_ShouldReturnExpectedResponses()
    {
        var provider = new StubRoleProvider();
        var controller = CreateRolesController(provider, new StubPrivilegeAuth());

        Assert.IsType<BadRequestObjectResult>(await controller.GetById(0));
        Assert.IsType<BadRequestObjectResult>(await controller.Create(new CreateRoleRequestDto { Codename = "", Name = "Test" }));
        Assert.IsType<BadRequestObjectResult>(await controller.Update(2, new UpdateRoleRequestDto { Codename = "ok", Name = "", Description = new string('X', 301) }));
        Assert.Equal(0, provider.TotalCalls);

        Assert.IsType<OkObjectResult>(await controller.List("A", "admin"));
        Assert.IsType<OkObjectResult>(await controller.GetById(2));
        var created = Assert.IsType<ObjectResult>(await controller.Create(ValidCreateRole()));
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        Assert.IsType<OkObjectResult>(await controller.Update(2, ValidUpdateRole()));
        Assert.IsType<OkObjectResult>(await controller.Deactivate(2));
        Assert.IsType<OkObjectResult>(await controller.Reactivate(2));
        Assert.Equal(6, provider.TotalCalls);
    }

    // =========================================================================
    // UsersController
    // =========================================================================

    [Fact]
    public async Task UsersController_WithoutToken_ShouldReturn401AcrossAllSixEndpoints()
    {
        var provider = new StubUserProvider();
        var privAuth = new StubPrivilegeAuth();
        var controller = CreateUsersController(provider, privAuth, bearerToken: null);

        Assert.IsType<UnauthorizedObjectResult>(await controller.List());
        Assert.IsType<UnauthorizedObjectResult>(await controller.GetById(2));
        Assert.IsType<UnauthorizedObjectResult>(await controller.Create(ValidCreateUser()));
        Assert.IsType<UnauthorizedObjectResult>(await controller.Update(2, ValidUpdateUser()));
        Assert.IsType<UnauthorizedObjectResult>(await controller.Deactivate(2));
        Assert.IsType<UnauthorizedObjectResult>(await controller.Reactivate(2));

        Assert.Equal(0, provider.TotalCalls);
    }

    [Fact]
    public async Task UsersController_WhenRbacDenied_ShouldReturn403AndEnforceActionMatrix()
    {
        var provider = new StubUserProvider();
        var privAuth = StubPrivilegeAuth.DenyForbidden();
        var controller = CreateUsersController(provider, privAuth);

        AssertStatus(403, await controller.List());
        Assert.Equal("/admsec/user", privAuth.LastModuleAction);
        Assert.Equal(PrivilegeAction.Read, privAuth.LastAction);

        AssertStatus(403, await controller.Create(ValidCreateUser()));
        Assert.Equal(PrivilegeAction.Create, privAuth.LastAction);

        AssertStatus(403, await controller.Update(2, ValidUpdateUser()));
        Assert.Equal(PrivilegeAction.Modify, privAuth.LastAction);

        AssertStatus(403, await controller.Deactivate(2));
        Assert.Equal(PrivilegeAction.Delete, privAuth.LastAction);

        AssertStatus(403, await controller.Reactivate(2));
        Assert.Equal(PrivilegeAction.Create, privAuth.LastAction);

        Assert.Equal(0, provider.TotalCalls);
    }

    [Fact]
    public async Task UsersController_ValidationAndHappyPath_ShouldValidateSelfPasswordAndEmail()
    {
        var provider = new StubUserProvider();
        var controller = CreateUsersController(provider, new StubPrivilegeAuth());

        // Missing password when sysauth == self -> 400
        var missingPw = ValidCreateUser();
        missingPw.Password = "";
        Assert.IsType<BadRequestObjectResult>(await controller.Create(missingPw));

        // Invalid email -> 400
        var invalidEmail = ValidCreateUser();
        invalidEmail.Email = "correo-invalido";
        Assert.IsType<BadRequestObjectResult>(await controller.Create(invalidEmail));

        // Dangerous avatar URI schemes (XSS/SSRF) -> 400
        foreach (var unsafeAvatar in new[] { "javascript:alert(1)", "data:text/html,<script>alert(1)</script>", "//evil.example/a.png", "file:///etc/passwd" })
        {
            var badAvatar = ValidCreateUser();
            badAvatar.Avatar = unsafeAvatar;
            Assert.IsType<BadRequestObjectResult>(await controller.Create(badAvatar));
        }

        Assert.Equal(0, provider.TotalCalls);

        // Safe relative or https avatar -> accepted
        var ldapUser = ValidCreateUser();
        ldapUser.Sysauth = "LDAP";
        ldapUser.Password = null;
        ldapUser.Avatar = "https://cdn.vogel.local/avatars/qa.png";
        var created = Assert.IsType<ObjectResult>(await controller.Create(ldapUser));
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);

        Assert.IsType<OkObjectResult>(await controller.List("A", "self", "qa"));
        Assert.IsType<OkObjectResult>(await controller.GetById(2));
        var safeUpdate = ValidUpdateUser();
        safeUpdate.Avatar = "/assets/avatars/qa.png";
        Assert.IsType<OkObjectResult>(await controller.Update(2, safeUpdate));
        Assert.IsType<OkObjectResult>(await controller.Deactivate(2));
        Assert.IsType<OkObjectResult>(await controller.Reactivate(2));

        Assert.Equal(6, provider.TotalCalls);
    }

    [Theory]
    [InlineData(typeof(SystemsController))]
    [InlineData(typeof(RolesController))]
    [InlineData(typeof(UsersController))]
    [InlineData(typeof(PrivilegesController))]
    public void AdminControllers_MutationEndpoints_ShouldHaveAdminMutationRateLimitingPolicy(Type controllerType)
    {
        foreach (var methodName in new[] { "Create", "Update", "Deactivate", "Reactivate" })
        {
            var method = controllerType.GetMethod(methodName);
            Assert.NotNull(method);
            var attr = method!.GetCustomAttributes(typeof(Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute), inherit: true)
                .Cast<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()
                .SingleOrDefault();
            Assert.NotNull(attr);
            Assert.Equal("AdminMutation", attr!.PolicyName);
        }
    }

    [Fact]
    public async Task RolesAndUsersControllers_WhenNotSystemAdmin_ShouldReturn403WithoutCallingProviderOrRbac()
    {
        var roleProvider = new StubRoleProvider();
        var rolePrivAuth = new StubPrivilegeAuth();
        var rolesController = CreateRolesController(roleProvider, rolePrivAuth, sysAdminAuth: StubSystemAdminAuth.DenyForbidden());

        AssertStatus(403, await rolesController.List());
        AssertStatus(403, await rolesController.GetById(2));
        AssertStatus(403, await rolesController.Create(ValidCreateRole()));
        AssertStatus(403, await rolesController.Update(2, ValidUpdateRole()));
        AssertStatus(403, await rolesController.Deactivate(2));
        AssertStatus(403, await rolesController.Reactivate(2));
        Assert.Equal(0, roleProvider.TotalCalls);
        Assert.Equal(0, rolePrivAuth.Calls);

        var userProvider = new StubUserProvider();
        var userPrivAuth = new StubPrivilegeAuth();
        var usersController = CreateUsersController(userProvider, userPrivAuth, sysAdminAuth: StubSystemAdminAuth.DenyForbidden());

        AssertStatus(403, await usersController.List());
        AssertStatus(403, await usersController.GetById(2));
        AssertStatus(403, await usersController.Create(ValidCreateUser()));
        AssertStatus(403, await usersController.Update(2, ValidUpdateUser()));
        AssertStatus(403, await usersController.Deactivate(2));
        AssertStatus(403, await usersController.Reactivate(2));
        Assert.Equal(0, userProvider.TotalCalls);
        Assert.Equal(0, userPrivAuth.Calls);
    }

    [Fact]
    public void SharedAdminDtos_ValidationMessages_ShouldNotExposeTechnicalFieldNames()
    {
        var invalidDtos = new object[]
        {
            new CreatePrivilegeRequestDto { Codename = "", GroupName = "", Title = "", Action = "" },
            new CreateRoleRequestDto { Codename = "", Name = "" },
            new CreateSystemRequestDto { Alias = "", Name = "", AuthOptions = [] },
            new CreateUserRequestDto { Username = "", Sysauth = "invalid", Mfa = "bad", FirstName = "", Email = "bad" }
        };

        var forbiddenTokens = new[] { "codename", "group_name", "first_name", "last_name", "sysauth", "is_admin", "id_parent", "del_description", "'self'", "'NO'" };

        foreach (var dto in invalidDtos)
        {
            var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
            var isValid = System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
                dto,
                new System.ComponentModel.DataAnnotations.ValidationContext(dto),
                results,
                validateAllProperties: true);

            Assert.False(isValid);
            Assert.NotEmpty(results);
            foreach (var r in results)
            {
                foreach (var token in forbiddenTokens)
                {
                    Assert.DoesNotContain(token, r.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }

    // =========================================================================
    // Helpers & Stubs
    // =========================================================================

    private static void AssertStatus(int expected, IActionResult result)
    {
        var obj = Assert.IsType<ObjectResult>(result);
        Assert.Equal(expected, obj.StatusCode);
    }

    private static CreateSystemRequestDto ValidCreateSystem() => new()
    {
        Alias = "QA_SYS",
        Name = "Sistema QA",
        AuthOptions = ["self", "OIDC"],
        AllowSelfRegistration = true
    };

    private static UpdateSystemRequestDto ValidUpdateSystem() => new()
    {
        Name = "Sistema QA Editado",
        AuthOptions = ["self"],
        AllowSelfRegistration = false
    };

    private static CreateRoleRequestDto ValidCreateRole() => new()
    {
        Codename = "qa_role",
        Name = "Rol QA",
        Description = "Descripción QA",
        IsAdmin = false
    };

    private static UpdateRoleRequestDto ValidUpdateRole() => new()
    {
        Codename = "qa_role_upd",
        Name = "Rol QA Editado",
        Description = "Actualizado",
        IsAdmin = true
    };

    private static CreateUserRequestDto ValidCreateUser() => new()
    {
        Username = "qa.user",
        Password = "QaPassword2026*",
        Sysauth = "self",
        Mfa = "NO",
        FirstName = "QA",
        LastName = "Tester",
        Email = "qa.user@vogel.local"
    };

    private static UpdateUserRequestDto ValidUpdateUser() => new()
    {
        Sysauth = "self",
        Mfa = "TOTP",
        FirstName = "QA Editado",
        LastName = "Tester",
        Email = "qa.user@vogel.local"
    };

    private static SystemsController CreateSystemsController(
        StubSystemProvider provider,
        StubSystemAdminAuth sysAdminAuth,
        StubPrivilegeAuth privAuth,
        string? bearerToken = "valid-token")
    {
        var c = new SystemsController(provider, sysAdminAuth, privAuth, NullLogger<SystemsController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        if (!string.IsNullOrEmpty(bearerToken))
        {
            c.HttpContext.Request.Headers.Authorization = $"Bearer {bearerToken}";
        }
        return c;
    }

    private static RolesController CreateRolesController(
        StubRoleProvider provider,
        StubPrivilegeAuth privAuth,
        string? bearerToken = "valid-token",
        StubSystemAdminAuth? sysAdminAuth = null)
    {
        var c = new RolesController(
            provider,
            sysAdminAuth ?? new StubSystemAdminAuth(),
            privAuth,
            NullLogger<RolesController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        if (!string.IsNullOrEmpty(bearerToken))
        {
            c.HttpContext.Request.Headers.Authorization = $"Bearer {bearerToken}";
        }
        return c;
    }

    private static UsersController CreateUsersController(
        StubUserProvider provider,
        StubPrivilegeAuth privAuth,
        string? bearerToken = "valid-token",
        StubSystemAdminAuth? sysAdminAuth = null)
    {
        var c = new UsersController(
            provider,
            sysAdminAuth ?? new StubSystemAdminAuth(),
            privAuth,
            NullLogger<UsersController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        if (!string.IsNullOrEmpty(bearerToken))
        {
            c.HttpContext.Request.Headers.Authorization = $"Bearer {bearerToken}";
        }
        return c;
    }

    private sealed class StubSystemAdminAuth : ISystemAdminAuthorizationService
    {
        public int Calls { get; private set; }
        public SystemAdminAuthorizationResult Result { get; init; } = new(true, StatusCodes.Status200OK, null);

        public static StubSystemAdminAuth DenyForbidden() => new()
        {
            Result = new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status403Forbidden,
                new BackendErrorDto(StatusCodes.Status403Forbidden, "Solo admin MicroID."))
        };

        public Task<bool> IsMicroIdSystemAdminAsync(string token, string? username = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.IsAuthorized);

        public Task<SystemAdminAuthorizationResult> AuthorizeMicroIdSystemAdminAsync(string token, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Result);
        }

        public Task<bool> IsConfiguredSystemAdminAsync(string token, string? username = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.IsAuthorized);

        public Task<SystemAdminAuthorizationResult> AuthorizeConfiguredSystemAdminAsync(string token, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Result);
        }

        public Task<TargetSystemResolutionResult> AuthorizeAndResolveTargetSystemAsync(string token, int? requestedSystemId, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Result.IsAuthorized
                ? new TargetSystemResolutionResult(true, StatusCodes.Status200OK, requestedSystemId, null)
                : new TargetSystemResolutionResult(false, Result.StatusCode, null, Result.Error));
        }
    }

    private sealed class StubPrivilegeAuth : IPrivilegeAuthorizationService
    {
        public int Calls { get; private set; }
        public string? LastModuleAction { get; private set; }
        public PrivilegeAction? LastAction { get; private set; }
        public PrivilegeAuthorizationResult Result { get; init; } = new(true, StatusCodes.Status200OK, null);

        public static StubPrivilegeAuth DenyForbidden() => new()
        {
            Result = new PrivilegeAuthorizationResult(
                false,
                StatusCodes.Status403Forbidden,
                new BackendErrorDto(StatusCodes.Status403Forbidden, "Sin permiso."))
        };

        public Task<PrivilegeAuthorizationResult> AuthorizeAsync(string token, string privilegeCodename, PrivilegeAction requiredAction, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastAction = requiredAction;
            return Task.FromResult(Result);
        }

        public Task<PrivilegeAuthorizationResult> AuthorizeByActionAsync(string token, string moduleAction, PrivilegeAction requiredAction, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastModuleAction = moduleAction;
            LastAction = requiredAction;
            return Task.FromResult(Result);
        }
    }

    private sealed class StubSystemProvider : ISystemAdminProviderService
    {
        public int TotalCalls { get; private set; }

        public Task<SystemAdminListResult> ListSystemsAsync(string token, string? status = null, bool? allowSelfRegistration = null, string? search = null, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new SystemAdminListResult(true, 200, new SystemAdminListResponseDto(), null));
        }

        public Task<SystemAdminDetailResult> GetSystemAsync(string token, int idSystem, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new SystemAdminDetailResult(true, 200, new SystemAdminItemDto { IdSystem = idSystem }, null));
        }

        public Task<CreateSystemResult> CreateSystemAsync(string token, CreateSystemRequestDto request, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new CreateSystemResult(true, 201, new CreateSystemResponseDto { IdSystem = 10, Alias = request.Alias }, null));
        }

        public Task<UpdateSystemResult> UpdateSystemAsync(string token, int idSystem, UpdateSystemRequestDto request, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new UpdateSystemResult(true, 200, new UpdateSystemResponseDto { IdSystem = idSystem, Updated = true }, null));
        }

        public Task<DeactivateSystemResult> DeactivateSystemAsync(string token, int idSystem, DeactivateSystemRequestDto? request = null, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new DeactivateSystemResult(true, 200, new DeactivateSystemResponseDto { IdSystem = idSystem, Status = "I" }, null));
        }

        public Task<ReactivateSystemResult> ReactivateSystemAsync(string token, int idSystem, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new ReactivateSystemResult(true, 200, new ReactivateSystemResponseDto { IdSystem = idSystem, Status = "A" }, null));
        }
    }

    private sealed class StubRoleProvider : IRoleAdminProviderService
    {
        public int TotalCalls { get; private set; }

        public Task<RoleAdminListResult> ListRolesAsync(string token, string? status = null, string? search = null, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new RoleAdminListResult(true, 200, new RoleAdminListResponseDto(), null));
        }

        public Task<RoleAdminDetailResult> GetRoleAsync(string token, int idRole, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new RoleAdminDetailResult(true, 200, new RoleAdminItemDto { IdRole = idRole }, null));
        }

        public Task<CreateRoleResult> CreateRoleAsync(string token, CreateRoleRequestDto request, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new CreateRoleResult(true, 201, new CreateRoleResponseDto { IdRole = 10 }, null));
        }

        public Task<UpdateRoleResult> UpdateRoleAsync(string token, int idRole, UpdateRoleRequestDto request, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new UpdateRoleResult(true, 200, new UpdateRoleResponseDto { IdRole = idRole, Updated = true }, null));
        }

        public Task<DeactivateRoleResult> DeactivateRoleAsync(string token, int idRole, DeactivateRoleRequestDto? request = null, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new DeactivateRoleResult(true, 200, new DeactivateRoleResponseDto { IdRole = idRole, Status = "I" }, null));
        }

        public Task<ReactivateRoleResult> ReactivateRoleAsync(string token, int idRole, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new ReactivateRoleResult(true, 200, new ReactivateRoleResponseDto { IdRole = idRole, Status = "A" }, null));
        }

        public Task<RolePrivilegesTreeResult> GetRolePrivilegesTreeAsync(string token, int idRole, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new RolePrivilegesTreeResult(true, 200, new RolePrivilegesTreeResponseDto { IdRole = idRole }, null));
        }

        public Task<SyncRolePrivilegesResult> SyncRolePrivilegesAsync(string token, int idRole, SyncRolePrivilegesRequestDto request, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new SyncRolePrivilegesResult(true, 200, new SyncRolePrivilegesResponseDto { IdRole = idRole }, null));
        }
    }

    private sealed class StubUserProvider : IUserAdminProviderService
    {
        public int TotalCalls { get; private set; }

        public Task<UserAdminListResult> ListUsersAsync(string token, string? status = null, string? sysauth = null, string? search = null, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new UserAdminListResult(true, 200, new UserAdminListResponseDto(), null));
        }

        public Task<UserAdminDetailResult> GetUserAsync(string token, int idUser, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new UserAdminDetailResult(true, 200, new UserAdminItemDto { IdUser = idUser }, null));
        }

        public Task<CreateUserResult> CreateUserAsync(string token, CreateUserRequestDto request, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new CreateUserResult(true, 201, new CreateUserResponseDto { IdUser = 10, Username = request.Username }, null));
        }

        public Task<UpdateUserResult> UpdateUserAsync(string token, int idUser, UpdateUserRequestDto request, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new UpdateUserResult(true, 200, new UpdateUserResponseDto { IdUser = idUser, Updated = true }, null));
        }

        public Task<DeactivateUserResult> DeactivateUserAsync(string token, int idUser, DeactivateUserRequestDto? request = null, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new DeactivateUserResult(true, 200, new DeactivateUserResponseDto { IdUser = idUser, Status = "I" }, null));
        }

        public Task<ReactivateUserResult> ReactivateUserAsync(string token, int idUser, CancellationToken cancellationToken = default, int? targetSystemId = null)
        {
            TotalCalls++;
            return Task.FromResult(new ReactivateUserResult(true, 200, new ReactivateUserResponseDto { IdUser = idUser, Status = "A" }, null));
        }

        public Task<UserAdminSearchResult> SearchGlobalUsersAsync(string token, string term, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new UserAdminSearchResult(true, 200, new UserSearchResponseDto(), null));
        }

        public Task<UserAdminEnrollResult> EnrollExistingUserAsync(string token, int idUser, EnrollExistingUserRequestDto request, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new UserAdminEnrollResult(true, 200, new EnrollExistingUserResponseDto { IdUser = idUser, IdSystem = 1, IdUserSystem = 1, Updated = true, Status = "A" }, null));
        }

        public Task<UserAdminSystemsResult> GetUserSystemsAsync(string token, int idUser, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new UserAdminSystemsResult(true, 200, new UserSystemsResponseDto { IdUser = idUser }, null));
        }

        public Task<UserAdminSyncSystemsResult> SyncUserSystemsAsync(string token, int idUser, SyncUserSystemsRequestDto request, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new UserAdminSyncSystemsResult(true, 200, new SyncUserSystemsResponseDto { IdUser = idUser }, null));
        }

        public Task<UserAdminAssignableRolesResult> ListAssignableRolesAsync(string token, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new UserAdminAssignableRolesResult(true, 200, new List<UserRoleAssignmentItemDto>(), null));
        }

        public Task<UserAdminRolesResult> GetUserRolesAsync(string token, int idUser, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new UserAdminRolesResult(true, 200, new UserRolesResponseDto { IdUser = idUser }, null));
        }

        public Task<UserAdminSyncRolesResult> SyncUserRolesAsync(string token, int idUser, SyncUserRolesRequestDto request, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            return Task.FromResult(new UserAdminSyncRolesResult(true, 200, new SyncUserRolesResponseDto { IdUser = idUser }, null));
        }
    }
}
