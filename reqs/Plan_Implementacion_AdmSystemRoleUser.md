# Plan de Implementación: Módulos CRUD `system`, `role` y `user`

**Fecha:** 2026-11-27  
**Rama:** `adm-system-role-user`  
**Documento de Requerimiento:** [Requerimiento_AdmSystemRoleUser.md](./Requerimiento_AdmSystemRoleUser.md)  
**Estado:** Aprobado — En implementación

---

## 1. Tablero de Seguimiento General

| Fase | Descripción | Estado | Responsable |
|---|---|---|---|
| **Fase 1** | Contratos compartidos (`Vogel.Shared`), `User.IsMicroIdSystemAdmin` y datos `Mock` RBAC | `[x]` Completada | Dev Full-Stack |
| **Fase 2** | Autorización Admin MicroID y filtrado de menú/privilegios en BFF (`Vogel.Server`) | `[x]` Completada | Dev Backend |
| **Fase 3** | Backend BFF Módulo `system` (`SystemsController`, `Api` + `Mock`) | `[x]` Completada | Dev Backend |
| **Fase 4** | Backend BFF Módulo `role` (`RolesController`, `Api` + `Mock`) | `[x]` Completada | Dev Backend |
| **Fase 5** | Backend BFF Módulo `user` (`UsersController`, `Api` + `Mock` + auto-vinculación `/sysusr/create`) | `[x]` Completada | Dev Backend |
| **Fase 6** | Frontend Blazor `AdmSystem` + ocultamiento estricto en menú/navegación (`Vogel.Client`) | `[x]` Completada | Dev Frontend |
| **Fase 7** | Frontend Blazor `AdmRole` y `AdmUser` (`Vogel.Client`) | `[x]` Completada | Dev Frontend |
| **Fase 8** | Pruebas unitarias completas (`Vogel.Tests`) y compilación limpia | `[x]` Completada | Dev Full-Stack |
| **Fase 9** | Auditoría de Seguridad de la Información (`vogel-infosec-guardian`) | `[x]` Completada | `vogel-infosec-guardian` |
| **Fase 10** | Verificación QA End-to-End en modos `Mock` y `Api` (`vogel-qa-verifier`) | `[x]` Completada | `vogel-qa-verifier` |
| **Fase 11** | Archivo documental en `VogelTestMicroID-Docs`, limpieza de `reqs/` y Pull Request a `main` | `[ ]` Pendiente | `vogel-req-analyst` |

---

## 2. Desglose de Fases y Tareas Verificables

### Fase 1 — Contratos Compartidos (`Vogel.Shared`) y Datos `Mock`
- `[x]` **T1.1** Crear `Vogel.Shared/DTOs/SystemAdminDtos.cs` (`SystemAdminItemDto`, `SystemAdminListResponseDto`, `CreateSystemRequestDto`, `CreateSystemResponseDto`, `UpdateSystemRequestDto`, `UpdateSystemResponseDto`, `DeactivateSystemRequestDto`, `DeactivateSystemResponseDto`, `ReactivateSystemResponseDto`).
- `[x]` **T1.2** Crear `Vogel.Shared/DTOs/RoleAdminDtos.cs` (`RoleAdminItemDto`, `RoleAdminListResponseDto`, `CreateRoleRequestDto`, `CreateRoleResponseDto`, `UpdateRoleRequestDto`, `UpdateRoleResponseDto`, `DeactivateRoleRequestDto`, `DeactivateRoleResponseDto`, `ReactivateRoleResponseDto`).
- `[x]` **T1.3** Crear `Vogel.Shared/DTOs/UserAdminDtos.cs` (`UserAdminItemDto`, `UserAdminListResponseDto`, `CreateUserRequestDto`, `CreateUserResponseDto`, `UpdateUserRequestDto`, `UpdateUserResponseDto`, `DeactivateUserRequestDto`, `DeactivateUserResponseDto`, `ReactivateUserResponseDto`).
- `[x]` **T1.4** Agregar `public bool IsMicroIdSystemAdmin { get; set; }` en `Vogel.Shared/Models/User.cs` (por defecto `false`, calculado únicamente en servidor).
- `[x]` **T1.5** Extender `Vogel.Shared/Services/MockDataService.cs` (sin romper pruebas existentes) con:
  - Privilegios `/admsec/system`, `/admsec/role`, `/admsec/user` bajo el árbol de Administración/Seguridad.
  - Permisos RBAC en `admin`, `jdoe`, `readonly_user`, `read_delete_user`, `create_only_user`.
  - Usuario de prueba `non_admin_sys_user` con privilegio `/admsec/system` (`Read/Create/Modify/Delete = true`) pero **sin rol `is_admin = true` en `MICROID`**.

### Fase 2 — Autorización Admin MicroID y Filtrado en BFF (`Vogel.Server`)
- `[x]` **T2.1** Configurar validación de sistema base `MICROID` (`SystemId == "MICROID"`, `SystemNumericId == 1`) en `MicroIdOptions` sin listas estáticas de usuarios administradores.
- `[x]` **T2.2** Crear interfaz `Vogel.Server/Services/ISystemAdminAuthorizationService.cs` con `IsMicroIdSystemAdminAsync(string token, string? username, CancellationToken ct)` y `AuthorizeMicroIdSystemAdminAsync(string token, CancellationToken ct)`.
- `[x]` **T2.3** Implementar `MicroIdSystemAdminAuthorizationService` (valida `SystemId == "MICROID"`, `SystemNumericId == 1`, sesión activa en `POST /auth`, usuario activo en `POST /user/get` y rol activo con `is_admin = true` en `MICROID` mediante **`POST /user/listrole`**, *fail-closed*) y `MockSystemAdminAuthorizationService` (valida rol activo con `is_admin = true` en `MICROID` / `id_system = 1`).
- `[x]` **T2.4** Actualizar `MicroIdAuthService` y `MockAuthProviderService` para asignar `User.IsMicroIdSystemAdmin` en login y **excluir** el privilegio `/admsec/system` en `LoginAsync` y `GetPrivilegesAsync` cuando el usuario no es administrador del sistema `MICROID`.
- `[x]` **T2.5** Actualizar `Vogel.Server/Middleware/SecurityHeadersMiddleware.cs` para incluir `/api/systems`, `/api/roles`, `/api/users` (y `/api/v1/*`) con `Cache-Control: no-store, no-cache` y `Pragma: no-cache`.

### Fase 3 — Backend BFF Módulo `system` (`Vogel.Server`)
- `[x]` **T3.1** Crear `Vogel.Server/Services/ISystemAdminProviderService.cs` con resultados tipados y los 6 métodos CRUD (`ListSystemsAsync`, `GetSystemAsync`, `CreateSystemAsync`, `UpdateSystemAsync`, `DeactivateSystemAsync`, `ReactivateSystemAsync`).
- `[x]` **T3.2** Crear `Vogel.Server/Models/MicroId/MicroIdSystemModels.cs` y `Vogel.Server/Services/MicroId/MicroIdSystemAdminService.cs` consumiendo `/supsys/list`, `/supsys/get`, `/supsys/create`, `/supsys/update`, `/supsys/delete`, `/supsys/reactivate` vía `IMicroIdApiClient`, bloqueando la inactivación del sistema base `MICROID` (`id == 1`).
- `[x]` **T3.3** Crear `Vogel.Server/Services/MockSystemAdminService.cs` thread-safe (`SemaphoreSlim`) replicando validaciones de `alias`, `auth_options`, unicidad y protección de `MICROID`.
- `[x]` **T3.4** Crear `Vogel.Server/Controllers/SystemsController.cs` (`api/systems`, `api/v1/systems`) validando en cada acción: token (`401`) → `ISystemAdminAuthorizationService` (`403`) → `IPrivilegeAuthorizationService.AuthorizeByActionAsync(token, "/admsec/system", ...)` (`403`) → validación payload (`400`/`422`) → proveedor.
- `[x]` **T3.5** Registrar `ISystemAdminAuthorizationService` e `ISystemAdminProviderService` en `Vogel.Server/Program.cs` según `AuthProvider`.

### Fase 4 — Backend BFF Módulo `role` (`Vogel.Server`)
- `[x]` **T4.1** Crear `Vogel.Server/Services/IRoleAdminProviderService.cs` con resultados tipados y los 6 métodos CRUD.
- `[x]` **T4.2** Crear `Vogel.Server/Models/MicroId/MicroIdRoleModels.cs` y `Vogel.Server/Services/MicroId/MicroIdRoleAdminService.cs` consumiendo `/role/*`, con *ownership check* anti-BOLA/IDOR contra `MicroIdOptions.SystemNumericId` en `Get`, `Update`, `Delete` y `Reactivate`.
- `[x]` **T4.3** Crear `Vogel.Server/Services/MockRoleAdminService.cs` thread-safe (`SemaphoreSlim`) replicando unicidad de `codename`, `is_admin`, inactivación y reactivación.
- `[x]` **T4.4** Crear `Vogel.Server/Controllers/RolesController.cs` (`api/roles`, `api/v1/roles`) con `AuthorizeByActionAsync(token, "/admsec/role", ...)` y registrar en `Program.cs`.

### Fase 5 — Backend BFF Módulo `user` (`Vogel.Server`)
- `[x]` **T5.1** Crear `Vogel.Server/Services/IUserAdminProviderService.cs` con resultados tipados y los 6 métodos CRUD.
- `[x]` **T5.2** Extender `Vogel.Server/Models/MicroId/MicroIdUserModels.cs` (y `MicroIdUserSystemModels.cs` para `/sysusr/create` y `/sysusr/get`) y crear `Vogel.Server/Services/MicroId/MicroIdUserAdminService.cs` con:
  - Auto-vinculación `POST /sysusr/create` tras `POST /user/create` usando `SystemNumericId`.
  - *Ownership check* anti-BOLA/IDOR vía `POST /sysusr/get` en `Get`, `Update` y `Delete`.
  - Bloqueo de auto-inactivación (`422`) comparando con el `username` del JWT.
  - Re-vinculación tras `POST /user/reactivate` si es necesario.
  - Cero logging de contraseñas.
- `[x]` **T5.3** Crear `Vogel.Server/Services/MockUserAdminService.cs` thread-safe (`SemaphoreSlim`) replicando reglas de negocio (`username` único, `sysauth`, `mfa`, `email`, bloqueo de auto-inactivación).
- `[x]` **T5.4** Crear `Vogel.Server/Controllers/UsersController.cs` (`api/users`, `api/v1/users`) con `AuthorizeByActionAsync(token, "/admsec/user", ...)` y registrar en `Program.cs`.

### Fase 6 — Frontend Blazor `AdmSystem` y Restricción de Menú (`Vogel.Client`)
- `[x]` **T6.1** Exponer `SessionState.IsMicroIdSystemAdmin` y actualizar `MainMenu.razor.cs` y `SecondaryMenu.razor.cs` para omitir defensivamente cualquier privilegio cuya acción sea `/admsec/system` cuando `!SessionState.IsMicroIdSystemAdmin` (nunca presente en DOM).
- `[x]` **T6.2** Crear `IAdmSystemStateService` / `AdmSystemStateService` y registrarlo en `Vogel.Client/Program.cs`.
- `[x]` **T6.3** Crear los componentes Code-Behind en `Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmSystem/`:
  - `AdmSystem.razor` / `.razor.cs` (`/admsec/system`)
  - `AdmSystemInfo.razor` / `.razor.cs`
  - `AdmSystemCapture.razor` / `.razor.cs` / `.razor.css`
  - `AdmSystemFilter.razor` / `.razor.cs` / `.razor.css`
  - `AdmSystemList.razor` / `.razor.cs` / `.razor.css`
  - `AdmSystemForm.razor` / `.razor.cs` (`/admsec/system/create` y `/admsec/system/edit`)
- `[x]` **T6.4** Verificar guard doble (`IsMicroIdSystemAdmin` + permisos RBAC) en `AdmSystem` y `AdmSystemForm` con redirección segura si `!IsMicroIdSystemAdmin`.

### Fase 7 — Frontend Blazor `AdmRole` y `AdmUser` (`Vogel.Client`)
- `[x]` **T7.1** Crear `IAdmRoleStateService` / `AdmRoleStateService` y `IAdmUserStateService` / `AdmUserStateService`, registrándolos en `Vogel.Client/Program.cs`.
- `[x]` **T7.2** Crear los componentes Code-Behind de `AdmRole` en `Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmRole/` (`AdmRole`, `AdmRoleInfo`, `AdmRoleCapture`, `AdmRoleFilter`, `AdmRoleList`, `AdmRoleForm` en `/admsec/role`, `/admsec/role/create`, `/admsec/role/edit`).
- `[x]` **T7.3** Crear los componentes Code-Behind de `AdmUser` en `Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmUser/` (`AdmUser`, `AdmUserInfo`, `AdmUserCapture`, `AdmUserFilter`, `AdmUserList`, `AdmUserForm` en `/admsec/user`, `/admsec/user/create`, `/admsec/user/edit`, con campo contraseña únicamente en creación `self`, `autocomplete="new-password"` y limpieza en memoria tras envío).

### Fase 8 — Pruebas Unitarias (`Vogel.Tests`) y Compilación
- `[x]` **T8.1** Pruebas unitarias de `SystemsController`, `RolesController` y `UsersController` (`401`, `403` RBAC, `403` no-admin MicroID en `SystemsController`, `400`/`422`, `200`/`201`, `Reactivate` exigiendo `Create`).
- `[x]` **T8.2** Pruebas unitarias de `MicroIdSystemAdminAuthorizationService`, `MockSystemAdminAuthorizationService` y exclusión de `/admsec/system` en `MicroIdAuthService`/`MockAuthProviderService`.
- `[x]` **T8.3** Pruebas unitarias de proveedores `Api` (anti-BOLA/IDOR, auto-vinculación `/sysusr/create`, bloqueo inactivación `MICROID`, bloqueo auto-inactivación usuario) y `Mock`.
- `[x]` **T8.4** Pruebas unitarias de `AdmSystemStateService`, `AdmRoleStateService`, `AdmUserStateService` y filtrado de menú para usuarios no-admin de MicroID.
- `[x]` **T8.5** Ejecutar `dotnet build Vogel.slnx` (0 errores, 0 advertencias) y `dotnet test Vogel.slnx --no-build` (100% en verde).

### Fase 9 — Auditoría de Seguridad de la Información (`vogel-infosec-guardian`)
- `[x]` **T9.1** Ejecutar auditoría completa de `vogel-infosec-guardian` cubriendo OWASP A01, *fail-closed*, restricción exclusiva Admin MicroID en backend/menú/DOM, anti-BOLA/IDOR, no-logging de contraseñas, `Cache-Control: no-store, no-cache`, cero URLs hardcodeadas y SVGs seguros.
- `[x]` **T9.2** Remediación de cualquier hallazgo crítico/alto/medio antes de avanzar a QA:
  - **Anti-BOLA/IDOR en `POST /api/users/{id}/reactivate` (`MicroIdUserAdminService`)**: validación previa de pertenencia como usuario inactivo del sistema configurado (`ListUsersAsync(status: "I")`) antes de invocar `POST /user/reactivate`, bloqueando con `422` la reactivación/vinculación cruzada de usuarios ajenos al sistema.
  - **Identidad *fail-closed* en inactivación de usuarios (`MicroIdUserAdminService` y `MockUserAdminService`)**: rechazo inmediato `401 Unauthorized` si el token/sesión no permite resolver el `username` autenticado antes de evaluar la regla anti auto-inactivación.
  - **Rate Limiting en mutaciones administrativas (`Program.cs` + controladores)**: política `AdminMutation` (`FixedWindowLimiter` de 60 req/min particionada por IP) aplicada con `[EnableRateLimiting("AdminMutation")]` sobre `Create`, `Update`, `Deactivate` y `Reactivate` en `SystemsController`, `RolesController`, `UsersController` y `PrivilegesController`.
  - **Prevención XSS/SSRF en campo `Avatar` (`UserAvatarValidator`)**: restricción estricta a rutas relativas seguras o URLs absolutas `http://`/`https://`, bloqueando esquemas ejecutables (`javascript:`, `data:`, `vbscript:`, `file:`) y rutas protocol-relative (`//`) en DTOs (`CreateUserRequestDto`, `UpdateUserRequestDto`), `UsersController`, proveedores `Api`/`Mock` y `AdmUserForm`.
  - **Endurecimiento de guards de renderizado y prefijos de ruta**: exclusión en DOM antes de que complete la redirección asíncrona (`@if (IsRouteAuthorized)` en `AdmSystemForm`, `AdmRoleForm` y `AdmUserForm`; `@if (SessionState.IsAuthenticated)` en `AdmRole` y `AdmUser`) y coincidencia por prefijo `admsec/system/*` en `MicroIdAuthService` y `MockAuthProviderService`.

### Fase 10 — Verificación QA End-to-End (`vogel-qa-verifier`)
- `[x]` **T10.1** Pruebas E2E en modo **`Mock`** con los perfiles `admin`, `non_admin_sys_user` (verificando ausencia total en menú/DOM y `403` en `/api/systems`), `readonly_user`, `read_delete_user`, `create_only_user` y `external_user` sobre `system`, `role` y `user` (**153/153 aserciones HTTP E2E superadas** en `http://localhost:5031`).
- `[x]` **T10.2** Pruebas E2E en modo **`Api`** contra instancia real de MicroID (`http://localhost:8021` + PostgreSQL + Keycloak) validando política *fail-closed* con `SystemAdminUsers = []`, CRUD completo + reactivación, auto-vinculación `/sysusr/create`, anti-BOLA/IDOR inter-sistema real, autorización en tiempo real vía `POST /auth`, restricción Admin MicroID (`--MicroId:SystemAdminUsers:0=admin_user`), cero exposición de contraseñas en HTTP/logs y limpieza de datos temporales (**75/75 aserciones HTTP E2E superadas** en `http://localhost:5032`).

### Fase 11 — Cierre Documental y Pull Request (`vogel-req-analyst`)
- `[ ]` **T11.1** Archivar los 2 documentos finales y generar `Cierre_RFC.md` en `VogelTestMicroID-Docs/rfc/rfc_YYYYMMDD_adm_system_role_user/`, actualizar `README.md`, hacer `commit` y `push`.
- `[ ]` **T11.2** Eliminar los documentos temporales de `reqs/` en la rama `adm-system-role-user`, subir la rama y abrir el Pull Request hacia `main`.

---

## 3. Registro de Seguimiento

| Fecha | Evento | Detalle |
|---|---|---|
| 2026-11-27 | Creación de rama y documentación | Rama `adm-system-role-user` creada desde `main`. Consultados contratos reales de MicroID en modo solo lectura. Definidas Opción B (validación Admin MicroID encapsulada) y Opción 1 (CRUD maestro + auto-vinculación `/sysusr/create`). Documentos generados en `reqs/` para revisión del usuario. |
| 2026-11-27 | Fase 1 completada | Aprobados documentos en `reqs/`. Implementados DTOs compartidos (`SystemAdminDtos.cs`, `RoleAdminDtos.cs`, `UserAdminDtos.cs` alineados con longitudes y validaciones reales de MicroID y sin exposición de contraseñas), propiedad `User.IsMicroIdSystemAdmin` (`false` por defecto) y extensión de `IMockDataService` / `MockDataService` con árbol de Seguridad (`Id = 3` `/admsec/menu`), privilegios `/admsec/system`, `/admsec/role`, `/admsec/user`, perfiles RBAC, `non_admin_sys_user` sin rol admin en `MICROID` y catálogos semilla de sistemas, roles, usuarios y relaciones. |
| 2026-11-27 | Fase 2 completada | Extendido `MicroIdOptions` y `appsettings.json` con `SystemAdminUsers` vacío por defecto (*fail-closed*). Creados `ISystemAdminAuthorizationService`, `MicroIdSystemAdminAuthorizationService` (validación criptográfica en servidor vía `/auth` + `SystemId == "MICROID"` + `SystemNumericId == 1` + allowlist) y `MockSystemAdminAuthorizationService` (sesión en `MockSessionStore` + rol activo `is_admin = true` en `MICROID`), registrados en `Program.cs`. Actualizados `MicroIdAuthService` y `MockAuthProviderService` para poblar `User.IsMicroIdSystemAdmin` y excluir `/admsec/system` en `LoginAsync` y `GetPrivilegesAsync` cuando no es admin MicroID. Extendido `SecurityHeadersMiddleware` con `Cache-Control: no-store, no-cache` y `Pragma: no-cache` para `/api/systems`, `/api/roles`, `/api/users` y `/api/v1/*`. |
| 2026-11-27 | Fase 3 completada | Implementados `ISystemAdminProviderService`, `MicroIdSystemModels`, `MicroIdSystemAdminService` (`/supsys/*` con protección anti-inactivación de `MICROID`), `MockSystemAdminService` (`SemaphoreSlim`) y `SystemsController` (`api/systems`, `api/v1/systems` con doble barrera `ISystemAdminAuthorizationService` + `AuthorizeByActionAsync` sobre `/admsec/system`), registrados en `Program.cs`. |
| 2026-11-27 | Fase 4 completada | Implementados `IRoleAdminProviderService`, `MicroIdRoleModels`, `MicroIdRoleAdminService` (`/role/*` con *ownership check* anti-BOLA/IDOR contra `MicroIdOptions.SystemNumericId`), `MockRoleAdminService` (`SemaphoreSlim`, unicidad de `codename` y `is_admin`) y `RolesController` (`api/roles`, `api/v1/roles` con `AuthorizeByActionAsync` sobre `/admsec/role`), registrados en `Program.cs`. |
| 2026-11-27 | Fase 5 completada | Implementados `IUserAdminProviderService`, `MicroIdUserSystemModels` + extensión de `MicroIdUserModels`, `MicroIdUserAdminService` (`/user/*` + auto-vinculación `/sysusr/create`, *ownership check* `/sysusr/get`, bloqueo de auto-inactivación `422`, re-vinculación en reactivación y cero logging de contraseñas), `MockUserAdminService` (`SemaphoreSlim`) y `UsersController` (`api/users`, `api/v1/users` con `AuthorizeByActionAsync` sobre `/admsec/user`), registrados en `Program.cs`. |
| 2026-11-27 | Fase 6 completada | Expuesto `SessionState.IsMicroIdSystemAdmin` con filtrado *fail-closed* de `/admsec/system` en `SessionState`, `MainMenu` y `SecondaryMenu`. Implementados `IAdmSystemStateService` / `AdmSystemStateService` y componentes Code-Behind completos de `AdmSystem` (`AdmSystem`, `AdmSystemInfo`, `AdmSystemCapture`, `AdmSystemFilter`, `AdmSystemList`, `AdmSystemForm`) con guard doble y ausencia total en DOM para no-admins de `MICROID`. |
| 2026-11-27 | Fase 7 completada | Implementados `IAdmRoleStateService` / `AdmRoleStateService` e `IAdmUserStateService` / `AdmUserStateService` registrados en `Vogel.Client/Program.cs`. Creados los componentes Code-Behind completos de `AdmRole` (`/admsec/role*`) y `AdmUser` (`/admsec/user*`, con campo de contraseña exclusivo para creación `self`, `autocomplete="new-password"` y limpieza inmediata en memoria). |
| 2026-11-27 | Fase 8 completada | Añadidas suites de pruebas unitarias en `Vogel.Tests` (`AdminControllersTests`, `SystemAdminAuthorizationTests`, `SystemRoleUserAdminServicesTests`, `ClientAdminStateAndMenuGuardTests`) cubriendo controladores, restricción exclusiva Admin MicroID, anti-BOLA/IDOR, auto-vinculación `/sysusr/create`, protección de `MICROID` y auto-inactivación, cero logging de contraseñas, servicios de estado y guards de menú. Compilación limpia (`0` advertencias, `0` errores) y 100% de pruebas en verde. |
| 2026-11-28 | Fase 9 completada | Auditoría integral de Seguridad de la Información (`vogel-infosec-guardian` — veredicto **APROBADO** tras remediaciones). Aplicadas y verificadas remediaciones de anti-BOLA/IDOR en reactivación de usuarios (`MicroIdUserAdminService`), evaluación *fail-closed* (`401`) de identidad en inactivación de usuarios (`Api` y `Mock`), política de Rate Limiting `AdminMutation` en todos los endpoints mutadores administrativos, `UserAvatarValidator` contra esquemas peligrosos (`javascript:`, `data:`, `file:`, `//`), guards `@if (IsRouteAuthorized)` / `@if (SessionState.IsAuthenticated)` en vistas y formularios Blazor y filtrado por prefijo `admsec/system/*`, junto con pruebas unitarias adicionales de seguridad. |
| 2026-11-28 | Fase 10 completada | Verificación QA End-to-End (`vogel-qa-verifier` — **APROBADA**, `CA-01` a `CA-10` 100% conformes). **`T10.1` (`Mock` en `:5031`, 153/153 aserciones superadas)**: carga `200 OK` de las 9 rutas Blazor (`/admsec/system*`, `/admsec/role*`, `/admsec/user*`); cabeceras `Cache-Control: no-store, no-cache`, `Pragma: no-cache`, `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff` en `/api/*` y `/api/v1/*`; `401` sin token y con token inválido; triple barrera Admin MicroID con `non_admin_sys_user` (`isMicroIdSystemAdmin == false`, `/admsec/system` excluido en `/api/auth/login` y `/api/auth/privileges`, y `403` en los 6 endpoints de `/api/systems`); matriz RBAC granular en los 3 módulos con `readonly_user`, `read_delete_user`, `create_only_user` y `external_user`; CRUD completo + reactivación con `admin`, bloqueo `422` en inactivación de `MICROID` (`id=1`) y auto-inactivación (`id=1`), anti-BOLA `404` en rol/usuario ajeno (`id=5`/`id=9`), rechazo `400` a `avatar: "javascript:alert(1)"` y cero exposición de contraseña en respuestas HTTP y `Vogel.Server/logs/`. **`T10.2` (`Api` en `:5032` contra MicroID real `:8021` + PostgreSQL + Keycloak, 75/75 aserciones superadas)**: **Prueba 1 (*fail-closed* `SystemAdminUsers = []`)**: tanto `carlos.gomez` (con `admsec/system` asignado en `MICROID_TEST`, `is_admin=false`) como `admin_user` obtuvieron `isMicroIdSystemAdmin == false`, exclusión de `admsec/system` y `403` en los 6 endpoints de `/api/systems`, manteniendo `200` en `/api/roles` y `/api/users` vía `POST /auth`. **Prueba 2 (`--MicroId:SystemAdminUsers:0=admin_user`)**: asociados los privilegios activos de seguridad al rol semilla `MICROID_ADMIN` (`id_role=1`, `is_admin=true`) vía `POST /role/add`; verificado bloqueo `403` persistente para `carlos.gomez` y acceso completo para `admin_user` (`isMicroIdSystemAdmin == true`): CRUD + reactivación en `/api/systems` (bloqueo `422` sobre `MICROID` `id=1`), `/api/roles` (incluyendo anti-BOLA `404` real contra rol creado en sistema secundario) y `/api/users` (creación `self` con auto-vinculación inmediata `POST /sysusr/create` verificada en `GET /api/users`, edición, bloqueo `422` de auto-inactivación, inactivación `status=I`, reactivación con re-vinculación y rechazo `400` a `javascript:alert(1)`). Todos los registros temporales (`qa_e2e_*`) quedaron inactivados (`status='I'`), `appsettings.json` permanece con `SystemAdminUsers: []`, cero procesos residuales y repositorio `MICROID` intacto (`git status --short` vacío). |
| 2026-11-29 | Ajuste Admin MicroID vía `/user/listrole` | Eliminada la lista estática `MicroId:SystemAdminUsers` de `MicroIdOptions` y `appsettings.json`. Actualizado `MicroIdSystemAdminAuthorizationService` para consultar dinámicamente en MicroID vía `POST /auth` + `POST /user/get` + `POST /user/listrole` (`id_system = 1`, `status = "A"`, `is_admin = true`), manteniendo comportamiento *fail-closed* sin acceso directo a base de datos. Actualizados contratos en `MicroIdUserModels`, pruebas unitarias en `SystemAdminAuthorizationTests` (`244/244` superadas, `0` advertencias, `0` errores) y documentos en `reqs/`. |
