# Requerimiento Funcional y Técnico: Módulos CRUD de Sistemas Soportados (`system`), Roles (`role`) y Usuarios (`user`)

**Fecha:** 2026-11-27  
**Rama:** `adm-system-role-user`  
**Módulos:** `AdmSystem` (`supported_system`), `AdmRole` (`role`), `AdmUser` (`user`)  
**Referencia Arquitectónica:** Módulo `AdmPriv` (`/admsec/priv`) y skill `.agents/skills/vogel-crud-module/SKILL.md`  
**Estado:** Aprobado — En implementación

---

## 1. Propósito

Implementar en `VogelTestMicroID` los tres módulos CRUD administrativos completos de seguridad bajo `AdmTools / AdmSecurity`:

1. **Administración de Sistemas Soportados (`AdmSystem` — `supported_system`)**: gestión del catálogo de sistemas integrados en MicroID (`alias`, `name`, `auth_options`, `allow_self_registration`, estado `A`/`I`).
2. **Administración de Roles (`AdmRole` — `role`)**: gestión de roles del sistema configurado (`codename`, `name`, `description`, `is_admin`, estado `A`/`I`).
3. **Administración de Usuarios (`AdmUser` — `app_user`)**: gestión de usuarios vinculados al sistema configurado (`username`, `password` solo en creación `self`, `sysauth`, `mfa`, `alias`, `first_name`, `last_name`, `email`, `avatar`, estado `A`/`I`), incluyendo vinculación automática del usuario recién creado al sistema configurado (`user_system`).

Adicionalmente, el módulo **`system`** incorpora una **restricción de seguridad estricta**: únicamente puede ser accedido y operado por un **usuario administrador del sistema `MICROID`** (rol activo con `is_admin = true` en `MICROID`). Si otro usuario no cumple esa condición —**aun cuando tenga asignado el privilegio del módulo `system`**—, no deberá ver la opción de menú ni ningún botón de acceso en el DOM y cualquier intento de acceso directo por URL o API será rechazado con `403 Forbidden`.

---

## 2. Alcance

### 2.1 Incluido en el Alcance

- **Contratos compartidos (`Vogel.Shared`):**
  - DTOs administrativos de `System`, `Role` y `User` (`*AdminItemDto`, `*AdminListResponseDto`, `Create*RequestDto/ResponseDto`, `Update*RequestDto/ResponseDto`, `Deactivate*RequestDto/ResponseDto`, `Reactivate*ResponseDto`).
  - Extensión segura de `User` con indicador `IsMicroIdSystemAdmin` (calculado exclusivamente en el BFF/servidor; nunca editable por el cliente).
  - Extensión de `MockDataService` con privilegios `/admsec/system`, `/admsec/role`, `/admsec/user` y usuarios de prueba RBAC, incluyendo un usuario de prueba que **posee el privilegio de `system` pero NO tiene rol `is_admin = true` en `MICROID`** para validar la restricción obligatoria.
- **Backend BFF desacoplado (`Vogel.Server`):**
  - Tres interfaces agnósticas de proveedor: `ISystemAdminProviderService`, `IRoleAdminProviderService`, `IUserAdminProviderService`.
  - Servicio/interfaz de autorización de administrador del sistema MicroID: `ISystemAdminAuthorizationService` (con implementaciones desacopladas para modo `Api` y modo `Mock`).
  - Implementaciones `Api` (MicroID) en `Vogel.Server/Services/MicroId/` con modelos de contrato, *ownership checks* anti-BOLA/IDOR, normalización de errores a `BackendErrorDto` y sanitización de logs.
  - Implementaciones `Mock` en memoria thread-safe (`SemaphoreSlim`) replicando validaciones y reglas de negocio de MicroID.
  - Tres controladores BFF agnósticos:
    - `SystemsController` (`api/systems`, `api/v1/systems`)
    - `RolesController` (`api/roles`, `api/v1/roles`)
    - `UsersController` (`api/users`, `api/v1/users`)
  - Filtrado en `IAuthProviderService` (`MicroIdAuthService` y `MockAuthProviderService`) para excluir el privilegio `/admsec/system` de la respuesta de login y `/api/auth/privileges` cuando el usuario no sea administrador del sistema `MICROID`.
  - Cobertura `Cache-Control: no-store, no-cache` y `Pragma: no-cache` en `SecurityHeadersMiddleware` para `/api/systems`, `/api/roles` y `/api/users` (y sus alias `/api/v1/*`).
- **Frontend Blazor Code-Behind (`Vogel.Client`):**
  - Tres servicios de estado: `IAdmSystemStateService` / `AdmSystemStateService`, `IAdmRoleStateService` / `AdmRoleStateService`, `IAdmUserStateService` / `AdmUserStateService`.
  - Tres módulos completos siguiendo el estándar de `AdmPriv` (`WorkViewFrame`, `BlockWork.ViewSet`, `InfoViewFrame`, `ListViewFrame`, formulario separado `/create` y `/edit` sin IDs en la URL, botones cuadrados de alto contraste solo ícono `32x32px`, sin footer duplicado y confirmación de salida únicamente en creación/edición):
    - `AdmSystem` (`/admsec/system`, `/admsec/system/create`, `/admsec/system/edit`)
    - `AdmRole` (`/admsec/role`, `/admsec/role/create`, `/admsec/role/edit`)
    - `AdmUser` (`/admsec/user`, `/admsec/user/create`, `/admsec/user/edit`)
  - Defensa adicional en `MainMenu`, `SecondaryMenu` y `SessionState` para garantizar que ningún enlace o botón hacia `/admsec/system` se renderice en el DOM si `!SessionState.IsMicroIdSystemAdmin`.
- **Calidad, Seguridad y QA:**
  - Pruebas unitarias completas en `Vogel.Tests` (controladores, proveedores `Api` y `Mock`, servicios de estado cliente y restricción admin de MicroID).
  - Auditoría de Seguridad de la Información obligatoria (`vogel-infosec-guardian`).
  - Verificación QA End-to-End (`vogel-qa-verifier`) en modo `Mock` y en modo `Api` contra MicroID real.

### 2.2 Fuera de Alcance

- Modificación de cualquier archivo del repositorio `F:\LABORATORIO\2026\MICROID` (solo lectura).
- Pantallas o flujos de gestión de relaciones:
  - Asignación/remoción de privilegios a roles (`POST /role/add`, `POST /role/remove`).
  - Asignación/remoción de roles a usuarios (`POST /user/addrole`, `POST /user/removerole`).
  - Gestión multi-sistema de vinculaciones `user_system` (`POST /sysusr/update`, `POST /sysusr/delete`, `POST /sysusr/listsys`, `POST /sysusr/oplistsys`), salvo la auto-vinculación `POST /sysusr/create` al crear un usuario en `AdmUser`.
  - Reseteo administrativo de contraseñas de terceros (`POST /user/changepw` desde `AdmUser`).
- Gestión de llaves de sistema (`POST /creds/*`).

---

## 3. Regla de Restricción Exclusiva del Módulo `system` (`supported_system`)

### 3.1 Regla de Negocio

Un usuario se considera **administrador del sistema `MICROID`** cuando posee un rol activo con `is_admin = true` asociado al sistema `MICROID` (`id_system = 1`).  
Solo un usuario que cumpla esta condición puede ver y utilizar el módulo `system`. Si otro usuario posee el privilegio de `system` pero **no** cumple esta condición, el acceso debe negarse completamente (tanto visualmente en menú/botones como en rutas Frontend y endpoints BFF).

### 3.2 Conciliación Técnica con los Contratos Actuales de MicroID (Opción B aprobada)

Al inspeccionar `MicroID.Api` en modo solo lectura se confirmó que ninguno de sus endpoints actuales (`/login`, `/auth`, `/user/get`, `/role/list`, `/sysusr/listsys`) retorna las filas de `user_role` ni un atributo `is_admin` del usuario autenticado. Por ello se implementa la **Opción B conciliada**, encapsulada detrás de `ISystemAdminAuthorizationService`:

1. **En modo `Api` (`MicroIdSystemAdminAuthorizationService`):**
   - Evalúa de forma estricta *fail-closed* dos condiciones simultáneas en `Vogel.Server`:
     1. La instancia apunta al sistema `MICROID`: `MicroId:SystemId` es `"MICROID"` (insensible a mayúsculas/minúsculas) **y** `MicroId:SystemNumericId == 1`.
     2. El `username` del usuario autenticado (extraído exclusivamente del JWT validado por MicroID vía `/auth` o `/login`, nunca desde parámetros o headers editables por el cliente) figura en la lista explícita `MicroId:SystemAdminUsers` configurada en `appsettings.json` / secretos de despliegue (representando a los usuarios con rol `is_admin = true` en `MICROID`).
   - Si `MicroId:SystemAdminUsers` está vacía o no configurada, el servicio retorna `false` (*fail-closed*).
   - Al estar encapsulado detrás de `ISystemAdminAuthorizationService`, si en el futuro `MicroID` expone `is_admin` o los roles del usuario en `/login` y `/auth`, bastará sustituir la consulta interna sin modificar controladores, DTOs ni vistas Blazor.
2. **En modo `Mock` (`MockSystemAdminAuthorizationService`):**
   - Evalúa directamente la regla de negocio sobre el modelo mock: verifica que el usuario tenga al menos un rol activo con `IsAdmin == true` vinculado al sistema `MICROID` (`IdSystem == 1`).
   - Se incluirán usuarios de prueba en `MockDataService`:
     - `admin` y `jdoe`: rol `MICROID_ADMIN` (`IdSystem = 1`, `IsAdmin = true`) + permisos CRUD completos en `adm_system`, `adm_role`, `adm_user`.
     - `non_admin_sys_user` (o equivalente): **sí posee** el privilegio `adm_system` (`/admsec/system`) con `Read/Create/Modify/Delete = true`, pero **no** tiene rol `IsAdmin = true` en `MICROID` → demuestra el ocultamiento total y bloqueo `403`.

### 3.3 Defensa en Profundidad (Triple Barrera)

| Capa | Comportamiento cuando `!IsMicroIdSystemAdmin` |
|---|---|
| **1. BFF Auth (`/api/auth/login`, `/api/auth/privileges`)** | Marca `User.IsMicroIdSystemAdmin = false` y **excluye** cualquier privilegio cuya acción normalizada coincida con `/admsec/system` antes de serializar la respuesta al cliente. |
| **2. Frontend (`MainMenu`, `SecondaryMenu`, `AdmSystem`, `AdmSystemForm`)** | `MainMenu` y `SecondaryMenu` filtran defensivamente cualquier privilegio cuya acción sea `/admsec/system` cuando `!SessionState.IsMicroIdSystemAdmin` (nunca se renderiza en el DOM; prohibido CSS `display:none`/`hidden`). Si el usuario navega manualmente a `/admsec/system`, `/admsec/system/create` o `/admsec/system/edit`, los guards redirigen inmediatamente a `/` sin renderizar controles ni disparar peticiones al API. |
| **3. BFF API (`SystemsController`)** | Antes de evaluar permisos RBAC o invocar al proveedor, cada uno de los 6 endpoints valida `ISystemAdminAuthorizationService.AuthorizeMicroIdSystemAdminAsync(token, ct)` y retorna **`403 Forbidden`** con mensaje genérico sanitizado si falla. |

---

## 4. Diseño de Arquitectura y Contratos BFF / MicroID

### 4.1 Principios Transversales

- **Autorización por ruta/acción (sin `codename` hardcodeado en backend ni `appsettings.json`):**
  - `SystemsController`: `ModuleAction = "/admsec/system"`
  - `RolesController`: `ModuleAction = "/admsec/role"`
  - `UsersController`: `ModuleAction = "/admsec/user"`
  - Cada controlador invoca `_privilegeAuthorization.AuthorizeByActionAsync(token, ModuleAction, requiredAction, ct)` (y en `SystemsController`, adicionalmente `_systemAdminAuthorization.AuthorizeMicroIdSystemAdminAsync(token, ct)`).
- **Matriz RBAC estándar por módulo:**
  - `Read` → `GET api/<recurso>` y `GET api/<recurso>/{id}`
  - `Create` → `POST api/<recurso>` y `POST api/<recurso>/{id}/reactivate`
  - `Modify` → `PUT api/<recurso>/{id}`
  - `Delete` → `DELETE api/<recurso>/{id}`
- **Cero URLs hardcodeadas:** todas las llamadas hacia MicroID usan `IMicroIdApiClient` con rutas relativas (`supsys/list`, `role/create`, `user/update`, `sysusr/create`, etc.).

### 4.2 Contratos BFF ↔ MicroID: Módulo `system` (`SystemsController`)

| Operación | Endpoint BFF | Permiso | Endpoint MicroID | Notas / Reglas |
|---|---|---|---|---|
| Listar | `GET /api/systems?status=&allowSelfRegistration=&search=` | Admin MicroID + `Read` | `POST /supsys/list` | Envía `filter` opcional (`status`, `allow_self_registration`, `search`). |
| Detalle | `GET /api/systems/{id}` | Admin MicroID + `Read` | `POST /supsys/get` | Envía `{ id_system: id }`. Si no existe o inactivo, normaliza `404`/`422`. |
| Crear | `POST /api/systems` | Admin MicroID + `Create` | `POST /supsys/create` | Campos: `alias` (`^[a-zA-Z0-9_-]+$`, máx. 50), `name` (máx. 150), `auth_options` (lista no vacía de `self`, `LDAP`, `OIDC`), `allow_self_registration` (`bool`). Retorna `201 Created`. |
| Actualizar | `PUT /api/systems/{id}` | Admin MicroID + `Modify` | `POST /supsys/update` | Modifica `name`, `auth_options`, `allow_self_registration` (`alias` inmutable). Valida `id > 0`. |
| Inactivar | `DELETE /api/systems/{id}` | Admin MicroID + `Delete` | `POST /supsys/delete` | Payload opcional `{ delDescription }` (máx. 500). **Protección de seguridad:** impedir inactivar el sistema base `MICROID` (`id == 1` o `alias == "MICROID"`) devolviendo `422 Unprocessable Entity` para evitar auto-bloqueo del sistema. Retorna conteos `cascadedUsers` y `cascadedUserRoles`. |
| Reactivar | `POST /api/systems/{id}/reactivate` | Admin MicroID + `Create` | `POST /supsys/reactivate` | Reactiva lógicamente sistema con `status = 'I'` a `'A'`. |

*(Rutas alias soportadas: `/api/v1/systems/...`)*

### 4.3 Contratos BFF ↔ MicroID: Módulo `role` (`RolesController`)

| Operación | Endpoint BFF | Permiso | Endpoint MicroID | Notas / Reglas |
|---|---|---|---|---|
| Listar | `GET /api/roles?status=&search=` | `Read` | `POST /role/list` | Envía `id_system = MicroId:SystemNumericId` y `filter` (`status`, `search`). |
| Detalle | `GET /api/roles/{id}` | `Read` | `POST /role/get` | **Anti-BOLA/IDOR:** verifica `detail.IdSystem == MicroId:SystemNumericId`; si no coincide, retorna `404 Not Found`. |
| Crear | `POST /api/roles` | `Create` | `POST /role/create` | Envía `id_system = MicroId:SystemNumericId` (nunca desde el cliente), `codename` (máx. 100), `name` (máx. 150), `description` (máx. 300), `is_admin` (`bool`). Retorna `201 Created`. |
| Actualizar | `PUT /api/roles/{id}` | `Modify` | `POST /role/get` + `POST /role/update` | **Anti-BOLA/IDOR:** valida pertenencia a `SystemNumericId` antes de actualizar `codename`, `name`, `description`, `is_admin`. |
| Inactivar | `DELETE /api/roles/{id}` | `Delete` | `POST /role/get` + `POST /role/delete` | **Anti-BOLA/IDOR:** valida pertenencia a `SystemNumericId`. Payload opcional `{ delDescription }`. Retorna `cascadedPrivileges` y `cascadedUsers`. |
| Reactivar | `POST /api/roles/{id}/reactivate` | `Create` | `POST /role/list` + `POST /role/reactivate` | **Anti-BOLA/IDOR:** verifica que el rol inactivo pertenezca a `SystemNumericId` consultando `/role/list` con `status = "I"` antes de reactivar. |

*(Rutas alias soportadas: `/api/v1/roles/...`)*

### 4.4 Contratos BFF ↔ MicroID: Módulo `user` (`UsersController`)

| Operación | Endpoint BFF | Permiso | Endpoint MicroID | Notas / Reglas |
|---|---|---|---|---|
| Listar | `GET /api/users?status=&sysauth=&search=` | `Read` | `POST /user/list` | Envía `id_system = MicroId:SystemNumericId` y `filter` (`status`, `sysauth`, `search`). |
| Detalle | `GET /api/users/{id}` | `Read` | `POST /sysusr/get` + `POST /user/get` | **Anti-BOLA/IDOR:** valida que el usuario esté vinculado a `SystemNumericId` mediante `POST /sysusr/get` (`{ id_system, id_user }`) antes de devolver `UserDetailResponse`. |
| Crear | `POST /api/users` | `Create` | `POST /user/create` + `POST /sysusr/create` | Campos: `username` (máx. 100), `password` (obligatoria si `sysauth == "self"`, máx. 128; omitida/ignorable en `LDAP`/`OIDC`), `sysauth` (`self`/`LDAP`/`OIDC`), `mfa` (`NO`/`TOTP`/`EMAIL`), `alias` (máx. 50), `first_name` (máx. 100), `last_name` (máx. 100), `email` (formato email válido, máx. 150), `avatar` (máx. 500). Tras crear en `/user/create`, invoca automáticamente `POST /sysusr/create` con `{ id_system: SystemNumericId, id_user }` para que el usuario quede matriculado en el sistema configurado y aparezca de inmediato en `/user/list`. Si `/sysusr/create` falla, retorna error descriptivo controlado informando la situación sin ocultar el fallo. Retorna `201 Created`. |
| Actualizar | `PUT /api/users/{id}` | `Modify` | `POST /sysusr/get` + `POST /user/update` | **Anti-BOLA/IDOR:** valida vinculación a `SystemNumericId`. Actualiza `sysauth`, `mfa`, `alias`, `first_name`, `last_name`, `email`, `avatar` (`username` inmutable; sin cambio de contraseña). |
| Inactivar | `DELETE /api/users/{id}` | `Delete` | `POST /sysusr/get` + `POST /user/delete` | **Anti-BOLA/IDOR:** valida vinculación a `SystemNumericId`. **Protección de seguridad:** impedir auto-inactivación del propio usuario autenticado (`422 Unprocessable Entity`). Payload opcional `{ delDescription }`. Retorna `idpDisabled`, `cascadedSystems`, `cascadedRoles`. |
| Reactivar | `POST /api/users/{id}/reactivate` | `Create` | `POST /user/list` (o `POST /user/get`) + `POST /user/reactivate` + `POST /sysusr/create` (si aplica) | Nota: al inactivar un usuario en MicroID, `user_system` se traslada en cascada a `user_system_hst`. Por tanto, en `AdmUser` la reactivación: (1) valida que el usuario existe con `status = 'I'`, (2) invoca `POST /user/reactivate`, y (3) re-vincula al sistema configurado vía `POST /sysusr/create` si no existe el vínculo activo, asegurando consistencia en el listado. *(Para listar usuarios inactivos en `AdmUser` cuando `user_system` fue movido a `_hst`, se documentará claramente el comportamiento de MicroID y en Mock se mantendrá visibilidad consistente de inactivos).* |

*(Rutas alias soportadas: `/api/v1/users/...`)*

---

## 5. Diseño UI / UX (`Vogel.Client`)

Todos los módulos siguen estrictamente el patrón visual y estructural de `AdmPriv` y la skill `vogel-crud-module`:

- **Arquitectura Blazor Code-Behind:** `.razor` + `.razor.cs` + `.razor.css`, cero `MarkupString` / HTML crudo.
- **Contenedor principal (`WorkViewFrame` + `BlockWork.ViewSet`):**
  - `*Info`: título, descripción y conteos (`Total`, `Activos`, `Inactivos`).
  - `*Capture`: botón **Crear** alineado a la derecha (`justify-content: flex-end`), estilo `HeaderWork` + `icons/plus.svg`, envuelto en `@if (CanCreate)`.
  - `*Filter`: filtros apilados verticalmente con etiqueta explícita a la izquierda (`for`/`id`), botón limpiar (`×`) y filtro de estado inicializado en `"A"` (Activos / Inactivos / Todos):
    - **`AdmSystemFilter`**: Estado (`A`/`I`/Todos), Autorregistro (`Todos`/`Sí`/`No`), búsqueda libre (`alias`/`name`).
    - **`AdmRoleFilter`**: Estado (`A`/`I`/Todos), Tipo (`Todos`/`Administrador`/`Estándar`), búsqueda libre (`codename`/`name`/`description`).
    - **`AdmUserFilter`**: Estado (`A`/`I`/Todos), Autenticación (`Todos`/`self`/`LDAP`/`OIDC`), búsqueda libre (`username`/`first_name`/`last_name`/`email`/`alias`).
  - `*List`:
    - Renderizado únicamente bajo `@if (CanRead)` (y además `IsMicroIdSystemAdmin` en `AdmSystem`). Si `!CanRead`, aviso de lectura restringida sin tabla en DOM.
    - Botones de acción cuadrados `32x32px` de alto contraste (`#1e293b`, borde `#334155`), **solo ícono** con `title` y `aria-label`:
      - Fila activa (`Status == "A"`): `icons/edit.svg` (`@if (CanModify)`) o `icons/view.svg` (`@else if (CanRead)`).
      - Fila inactiva (`Status == "I"`): `icons/reactivate.svg` (`@if (CanCreate)`) con bloqueo contra doble clic (`ReactivatingId`).
    - Columnas clave:
      - `AdmSystemList`: ID, Alias, Nombre, Opciones Auth (badges `self`/`LDAP`/`OIDC`), Autorregistro (`Sí`/`No`), Estado, Acciones.
      - `AdmRoleList`: ID, Codename, Nombre, Admin (`Sí`/`No`), Estado, Acciones.
      - `AdmUserList`: ID, Usuario (`username`), Nombre completo, Correo, Autenticación (`sysauth`), MFA, Estado, Acciones.
  - `*Form` (rutas separadas `/create` y `/edit`, sin IDs en URL; ID tomado de `State.SelectedEditId`):
    - Guards estrictos en `OnParametersSetAsync` (`/create` exige `CanCreate`; `/edit` exige `CanRead`; en `AdmSystemForm` ambos exigen además `IsMicroIdSystemAdmin`).
    - Modo solo lectura (`IsReadOnlyView = IsEditMode && !CanModify`): título `"Detalle de <Entidad>"`, inputs `disabled`, botón guardar ausente del DOM (`@if (CanSubmitForm)`).
    - Sección de inactivación independiente bajo `@if (CanShowDeactivateSection)` (`IsEditMode && CanDelete && !IsDeactivated && !LoadFailed`), con confirmación modal/inline y campo opcional de motivo (`del_description`).
    - Salida única mediante el botón **Salir** de `HeaderWork` (`OnExit`), solicitando confirmación únicamente en modo Creación/Edición y saliendo directo en modo solo consulta.
    - En `AdmUserForm`: el campo de contraseña (`type="password"`) solo se renderiza en modo creación cuando `sysauth == "self"`, con `autocomplete="new-password"`, validación de longitud/presencia y limpieza inmediata de la variable tras el envío.

---

## 6. Requisitos de Seguridad de la Información (InfoSec)

1. **OWASP A01 — Broken Access Control & Restricción Admin MicroID:**
   - Validación *fail-closed* en servidor para todos los endpoints (`401` sin token, `403` sin permiso RBAC o sin rol admin MicroID en `SystemsController`).
   - En Frontend, ningún botón, enlace de menú ni formulario no autorizado debe existir en el DOM (`@if`), prohibiendo ocultamiento solo por CSS o `disabled`.
   - En `AdmSystem`, el privilegio `/admsec/system` se excluye tanto en el BFF (`/api/auth/login`, `/api/auth/privileges`) como en `MainMenu`/`SecondaryMenu` cuando `!IsMicroIdSystemAdmin`.
2. **Anti-BOLA / IDOR:**
   - `id_system` en `RolesController` y `UsersController` se resuelve exclusivamente desde `MicroIdOptions.SystemNumericId` en el servidor (nunca desde el payload del cliente).
   - Validación explícita de pertenencia al sistema configurado antes de consultar detalle o mutar roles y usuarios.
3. **Protección de Credenciales y PII:**
   - Contraseñas de creación de usuario jamás registradas en logs, jamás devueltas en DTOs de respuesta y limpiadas de memoria en el formulario tras enviarse.
   - `SecurityHeadersMiddleware` aplica `Cache-Control: no-store, no-cache` y `Pragma: no-cache` en `/api/systems`, `/api/roles`, `/api/users` y sus alias `/api/v1/*`.
4. **Prevención de Log Forging e Inyección / XSS:**
   - Sanitización (`SanitizeForLog`) de todo dato de entrada/identificador antes de escribir logs en `Vogel.Server`.
   - Cero `MarkupString` en `Vogel.Client`; validación de longitud máxima y formato (`alias`, `email`, `sysauth`, `auth_options`) en cliente y servidor.
   - SVGs reutilizados o nuevos estrictamente libres de `<script>`, `foreignObject`, eventos `on*` y referencias externas.
5. **Auditoría Obligatoria:**
   - Revisión formal del agente `vogel-infosec-guardian` antes de pasar a QA End-to-End y PR.

---

## 7. Criterios de Aceptación

| ID | Criterio de Aceptación |
|---|---|
| **CA-01** | **Restricción exclusiva Admin MicroID en `system` (Menú y DOM):** Un usuario autenticado que **posea el privilegio `/admsec/system`** pero **no** sea administrador del sistema `MICROID` no ve la opción en `MainMenu` ni en `SecondaryMenu` (ausente del DOM), y al navegar manualmente a `/admsec/system`, `/admsec/system/create` o `/admsec/system/edit` es redirigido sin renderizar el módulo ni invocar `/api/systems`. |
| **CA-02** | **Restricción exclusiva Admin MicroID en `system` (Backend BFF):** Cualquier petición a los 6 endpoints de `/api/systems` realizada por un usuario que no sea administrador del sistema `MICROID` (aun teniendo el privilegio `/admsec/system`) responde `403 Forbidden` sin invocar al proveedor. |
| **CA-03** | **CRUD completo de `system` para Admin MicroID:** Un administrador del sistema `MICROID` con permisos RBAC puede listar, filtrar, ver detalle, crear, editar, inactivar (excepto el sistema base `MICROID`, rechazado con `422`) y reactivar sistemas soportados, tanto en modo `Mock` como en modo `Api`. |
| **CA-04** | **CRUD completo de `role`:** Un usuario con permisos RBAC sobre `/admsec/role` puede listar, filtrar (estado, `is_admin`, texto), ver detalle, crear, editar, inactivar y reactivar roles del sistema configurado, con validación anti-BOLA/IDOR por `SystemNumericId`. |
| **CA-05** | **CRUD completo de `user` + auto-vinculación:** Un usuario con permisos RBAC sobre `/admsec/user` puede listar, filtrar (estado, `sysauth`, texto), ver detalle, crear (vinculándose automáticamente al sistema configurado vía `/sysusr/create` para aparecer de inmediato en el listado), editar, inactivar (bloqueando auto-inactivación con `422`) y reactivar usuarios. |
| **CA-06** | **Matriz RBAC granular en los 3 módulos:** Los permisos `Read`, `Create`, `Modify` y `Delete` se aplican de forma idéntica a `AdmPriv` tanto en servidor (`403 Forbidden`) como en DOM (ausencia de botones **Crear**, **Editar**, **Reactivar**, **Guardar Cambios** y sección **Inactivación** cuando no aplica; modo solo lectura cuando `Read && !Modify`; `Reactivate` exigiendo `Create`). |
| **CA-07** | **Autorización por ruta/acción sin codenames quemados:** Los 3 controladores autorizan mediante `AuthorizeByActionAsync` usando `/admsec/system`, `/admsec/role` y `/admsec/user`, sin hardcodear codenames ni agregar mapeos de codenames en `appsettings.json`. |
| **CA-08** | **Desacoplamiento y modo dual `Api`/`Mock`:** Los controladores no referencian implementaciones `MicroId*` ni `Mock*`, cero URLs hardcodeadas en código fuente, y ambos modos (`Api` y `Mock`) operan correctamente. |
| **CA-09** | **Seguridad de cabeceras y credenciales:** `/api/systems`, `/api/roles` y `/api/users` (y `/api/v1/*`) retornan `Cache-Control: no-store, no-cache`; ninguna contraseña aparece en logs ni en respuestas HTTP. |
| **CA-10** | **Calidad, InfoSec y QA:** `dotnet build Vogel.slnx` (0 errores, 0 advertencias), `dotnet test Vogel.slnx --no-build` (100% en verde), dictamen aprobado de `vogel-infosec-guardian` y verificación QA End-to-End exitosa de `vogel-qa-verifier` en `Mock` y `Api`. |
