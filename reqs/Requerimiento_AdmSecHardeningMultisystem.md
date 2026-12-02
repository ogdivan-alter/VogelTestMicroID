# Requerimiento Funcional y Técnico: Endurecimiento Admin RBAC, Selector Multi-Sistema, Limpieza UI y Cierre Inmediato por Sesión Caducada (Issues #11, #12, #13 y #15)

**Fecha:** 2026-11-29 (Actualizado: 2026-12-01 por incorporación de Issue #15)  
**Rama:** `adm-sec-hardening-multisystem` (creada desde `main` tras merge de PR #14)  
**Issues vinculados:** `#11`, `#12`, `#13`, `#15`  
**Módulos impactados:** `AdmSystem`, `AdmRole`, `AdmUser`, `AdmPriv`, Menú de Seguridad (`MainMenu` / `SecondaryMenu`), `AuthGuard` / `HttpClient` / `SessionValidationService` / `LoginView`, BFF Auth, `SessionController` y Controladores Administrativos  
**Estado:** Pendiente de aprobación del usuario (ampliación de alcance por Issue #15)

---

## 1. Propósito

Atender de forma integral cuatro mejoras críticas de seguridad, usabilidad y operación multi-sistema sobre los módulos administrativos de seguridad (`AdmSystem`, `AdmPriv`, `AdmRole`, `AdmUser`) y el control transversal de vigencia de sesión:

1. **Issue #11 — Cero exposición de nombres de campos internos y valores técnicos en la interfaz:** Eliminar toda aparición de identificadores técnicos de base de datos/API o valores crudos (por ejemplo `is_admin = true`, `id_parent`, `ID_PARENT`, `del_description`, `username`, `sysauth`, `allow_self_registration`, `codename`, `status`, `'self'`, `'NO'`, etc.) en etiquetas, encabezados de tablas, textos de ayuda, placeholders, tooltips y mensajes de validación visibles al usuario final en toda la sección `AdmSecurity` y sus mensajes de error BFF/DTO.
2. **Issue #12 — Selector de Sistema para Administradores de MicroID en `Roles`, `Usuarios` y `Privilegios`:** Permitir que un **Administrador del sistema base MicroID** (usuario con rol activo de administrador en `MICROID`) pueda seleccionar el sistema destino en el área de Sistema de los formularios de **Roles**, **Privilegios** y **Usuarios** (así como filtrar/gestionar registros del sistema elegido en el listado), mientras que para un **Administrador de otro sistema** (no administrador de MicroID) el campo se muestra como texto de solo lectura fijado automáticamente al sistema en el que inició sesión, y el BFF impone dicho sistema de forma estricta (anti-BOLA/IDOR).
3. **Issue #13 — Exclusividad de módulos `Usuario`, `Privilegio` y `Rol` para Usuarios Administradores:** Restringir la visibilidad en menú/DOM, navegación directa y consumo de API de los módulos `/admsec/user`, `/admsec/priv` y `/admsec/role` únicamente a usuarios que posean un **rol activo de administrador en el sistema donde iniciaron sesión** (además de mantener `/admsec/system` exclusivo para administradores del sistema base `MICROID`). Un usuario sin rol de administrador —aun si tuviese asignado el privilegio del módulo— no verá la opción en menú ni botones en DOM y recibirá `403 Forbidden` en los endpoints correspondientes.
4. **Issue #15 — Sesión caducada no debe permitir acceder ni navegar por módulos:** Garantizar que, en el instante en que la sesión del usuario caduque o sea invalidada por el servidor/proveedor de identidad (respuesta `401 Unauthorized` en cualquier llamada BFF o fallo en `/api/session/validate`), el cliente **limpie inmediatamente todo estado y almacenamiento de sesión, desmonte del DOM cualquier vista/menú protegido y redirija automáticamente al usuario a `/login`** con un mensaje claro de sesión expirada, impidiendo cualquier navegación adicional a módulos u opciones del sistema.

---

## 2. Alcance

### 2.1 Incluido en el Alcance

#### A. Issue #13 — Exclusividad de Módulos Administrativos para Administradores del Sistema
- **Contratos compartidos (`Vogel.Shared`):**
  - Agregar `public bool IsSystemAdmin { get; set; }` en `Vogel.Shared/Models/User.cs` (por defecto `false`, calculado únicamente en el BFF/servidor; nunca editable por el cliente).
  - Mantener `User.IsMicroIdSystemAdmin` (exclusivo para rol activo administrador en el sistema base `MICROID`, `id_system = 1`).
  - Nota de relación: si la instancia corre contra `MICROID` (`id_system = 1`), `IsSystemAdmin` coincide con `IsMicroIdSystemAdmin`; si corre contra un sistema satélite (`id_system = N`), `IsSystemAdmin` valida rol activo administrador en `id_system = N`, mientras `IsMicroIdSystemAdmin` permanece `false`.
  - Extender `IMockDataService` / `MockDataService` con `HasActiveSystemAdminRoleAsync(string? username, int idSystem)` y perfiles de prueba explícitos en modo `Mock` para validar:
    - Usuario **Administrador de MicroID** (`admin`, `jdoe`): `IsMicroIdSystemAdmin = true`, `IsSystemAdmin = true` → acceso a `/admsec/system`, `/admsec/priv`, `/admsec/role`, `/admsec/user` + selector multi-sistema.
    - Usuario **Administrador de sistema no-MicroID** (o escenario configurable en pruebas): `IsMicroIdSystemAdmin = false`, `IsSystemAdmin = true` → sin acceso a `/admsec/system`, acceso a `/admsec/priv`, `/admsec/role`, `/admsec/user` sin selector de sistema (fijado al sistema logueado).
    - Usuario **No Administrador con privilegios asignados** (`non_admin_sys_user` / perfiles no-admin): `IsMicroIdSystemAdmin = false`, `IsSystemAdmin = false` → exclusión total en menú, DOM y API (`403 Forbidden`) de `/admsec/system`, `/admsec/priv`, `/admsec/role` y `/admsec/user`.
- **Backend BFF (`Vogel.Server`):**
  - Extender `ISystemAdminAuthorizationService` (con implementaciones `MicroIdSystemAdminAuthorizationService` y `MockSystemAdminAuthorizationService`) con:
    - `IsConfiguredSystemAdminAsync(string token, string? username, CancellationToken ct)`
    - `AuthorizeConfiguredSystemAdminAsync(string token, CancellationToken ct)`
    - En modo `Api`: valida en tiempo real vía `POST /auth` + `POST /user/get` + **`POST /user/listrole`** usando `IdSystem = _options.SystemNumericId` y filtro `{ status: "A", is_admin: true }` (*fail-closed*).
  - Actualizar `MicroIdAuthService` y `MockAuthProviderService`:
    - Poblar `User.IsSystemAdmin` y `User.IsMicroIdSystemAdmin` en `LoginAsync`.
    - Excluir `/admsec/system` (y subrutas) cuando `!isMicroIdSystemAdmin`.
    - Excluir `/admsec/priv`, `/admsec/role` y `/admsec/user` (y subrutas) cuando `!isSystemAdmin` tanto en `LoginAsync` como en `GetPrivilegesAsync`.
  - Actualizar `PrivilegesController`, `RolesController` y `UsersController` para aplicar doble barrera obligatoria en todos sus endpoints:
    1. Token válido (`401`)
    2. `AuthorizeConfiguredSystemAdminAsync(token, ct)` (`403 Forbidden`)
    3. `AuthorizeByActionAsync(token, ModuleAction, requiredAction, ct)` (`403 Forbidden`)
- **Frontend Blazor (`Vogel.Client`):**
  - Exponer `SessionState.IsSystemAdmin` y helpers de clasificación de rutas administrativas (`IsSystemAdminModuleAction` para `/admsec/system*` e `IsAdminOnlySecurityModuleAction` para `/admsec/priv*`, `/admsec/role*`, `/admsec/user*`).
  - Filtrar defensivamente en `SessionState`, `MainMenu.razor.cs` y `SecondaryMenu.razor.cs` para que ninguna opción de menú de `/admsec/priv`, `/admsec/role` o `/admsec/user` exista en el DOM si `!SessionState.IsSystemAdmin`.
  - Incorporar guard estricto (`@if (SessionState.IsAuthenticated && SessionState.IsSystemAdmin)` + redirección inmediata a `/` en `OnInitializedAsync` / `OnParametersSetAsync` sin disparar llamadas al API) en `AdmPriv`, `AdmPrivForm`, `AdmRole`, `AdmRoleForm`, `AdmUser` y `AdmUserForm`.

#### B. Issue #12 — Selector Multi-Sistema para Administradores de MicroID en `Roles`, `Privilegios` y `Usuarios`
- **Comportamiento de Negocio y Seguridad:**
  - **Cuando `IsMicroIdSystemAdmin == true` (Administrador de MicroID):**
    - En el **Formulario** (`AdmRoleForm`, `AdmPrivForm`, `AdmUserForm`), en el área donde actualmente se muestra el sistema:
      - En **Creación**: se renderiza un selector desplegable (`<select>`) cargado con los sistemas soportados activos (`GET /api/systems?status=A`), preseleccionado con el sistema activo del filtro (o el sistema configurado por defecto).
      - En `AdmPrivForm` (Creación): al cambiar el sistema seleccionado en el dropdown, se recarga automáticamente la lista de privilegios padre disponibles pertenecientes a ese sistema destino (evitando referencias cruzadas entre sistemas).
      - En **Edición**:
        - En `AdmRoleForm` y `AdmPrivForm`: el sistema se muestra como campo de texto no editable con el sistema real al que pertenece el registro (dado que en MicroID `POST /role/update` y `POST /privilege/update` no permiten reasignar `id_system`).
        - En `AdmUserForm`: el sistema se muestra con el contexto del sistema gestionado en el filtro/registro (no editable para evitar reasignaciones implícitas sin gestión de relaciones `sysusr/delete`, fuera de alcance).
    - En el **Filtro / Listado** (`AdmRoleFilter`, `AdmPrivFilter`, `AdmUserFilter`):
      - Se muestra el selector de Sistema (sistemas activos, por defecto el sistema configurado) para que el Administrador de MicroID pueda consultar, filtrar, editar, inactivar y reactivar los registros de cualquier sistema que gestione.
  - **Cuando `IsMicroIdSystemAdmin == false` (Administrador de un sistema distinto de MicroID):**
    - El selector de sistema **no se renderiza en el DOM** (`@if (SessionState.IsMicroIdSystemAdmin)`).
    - En los formularios se visualiza el campo de texto **no editable** con el sistema donde inició sesión.
    - En el BFF, cualquier parámetro `idSystem` enviado maliciosamente por el cliente es **ignorado o rechazado**, forzando siempre `MicroIdOptions.SystemNumericId` (prevención estricta anti-BOLA/IDOR).
- **Contratos BFF y Proveedores (`Vogel.Shared` y `Vogel.Server`):**
  - Extender `CreateRoleRequestDto`, `CreatePrivilegeRequestDto` y `CreateUserRequestDto` con `public int? IdSystem { get; set; }` opcional.
  - Extender endpoints de `RolesController`, `PrivilegesController` y `UsersController` para aceptar `int? idSystem = null` en `List`, `GetById`, `Update`, `Deactivate` y `Reactivate` (query param opcional `?idSystem=`):
    - El controlador resuelve el `effectiveSystemId` de forma segura en servidor:
      - Si el usuario **es Administrador de MicroID** (`IsMicroIdSystemAdminAsync == true`) y se proporcionó `idSystem > 0`, usa `idSystem`; en caso contrario usa el sistema configurado.
      - Si el usuario **NO es Administrador de MicroID**, ignora cualquier `idSystem` diferente al configurado (o retorna `403 Forbidden` ante intento explícito de manipulación de otro `idSystem`, *fail-closed*) y opera exclusivamente sobre `SystemNumericId`.
  - Actualizar `IRoleAdminProviderService`, `IPrivilegeAdminProviderService`, `IUserAdminProviderService` y sus implementaciones `Api` y `Mock` para recibir el `int? targetSystemId` ya autorizado por el controlador y validar propiedad contra ese `effectiveSystemId` (sin perder aislamiento anti-BOLA).

#### C. Issue #11 — Eliminación de Nombres Técnicos de Campos y Valores en UI y Mensajes
- Auditoría exhaustiva y reemplazo por lenguaje natural de negocio en español en **todos los componentes** bajo `Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/` (`AdmPriv`, `AdmRole`, `AdmSystem`, `AdmUser`) y mensajes visibles al usuario en DTOs/Controladores/Servicios:
  - Ejemplos concretos a corregir:
    - `Rol Administrador (is_admin = true)` → `Rol Administrador` (con texto de ayuda en lenguaje natural, sin `is_admin` ni `true`).
    - `ID_PARENT` / `Filtrar por id_parent...` / `Privilegio Padre (id_parent)` → `Privilegio Padre` / `Filtrar por ID de privilegio padre...`.
    - Encabezados de tabla en `AdmPrivList.razor`: `codename` → `Código`, `id_parent` → `Padre`, `status` → `Estado`.
    - `Codename *` / `Filtrar por codename...` → `Código *` / `Filtrar por código, nombre o descripción...`.
    - `Motivo de inactivación (del_description)` → `Motivo de inactivación`.
    - `Ícono (Icon)` → `Ícono`.
    - `Nombre de Usuario (username) *` / `El identificador username del usuario es inmutable.` / `Opcional (por defecto username)` → `Nombre de Usuario *` / `El nombre de usuario no se puede modificar.` / `Opcional (por defecto el nombre de usuario)`.
    - `Método de Autenticación (sysauth) *` / `self (Interna)` / `Obligatoria para autenticación interna ('self')` → `Método de Autenticación *` / `Interna` / `Directorio Activo (LDAP)` / `Proveedor Externo (OIDC)` / `Obligatoria para autenticación interna.`. *(Los atributos HTML `value="self"`, `value="LDAP"`, `value="OIDC"` se mantienen internamente para el contrato API, pero el texto visible y badges en tabla muestran etiquetas de negocio limpias).*
    - `NO (Deshabilitado)` / `TOTP (Aplicación autenticadora)` / `EMAIL (Código por correo)` → `Deshabilitado` / `Aplicación autenticadora` / `Código por correo`.
    - `Correo Electrónico (email) *` → `Correo Electrónico *`.
    - `Permitir autorregistro de usuarios (allow_self_registration)` → `Permitir autorregistro de usuarios`.
    - Mensajes de validación en formularios, DTOs y controladores: reemplazar referencias como `"El campo codename..."`, `"El campo sysauth..."`, `"El campo mfa..."`, `"El campo username..."`, `"El campo del_description..."`, `"El campo email..."` por etiquetas legibles (`"El código..."`, `"El método de autenticación..."`, `"La verificación en dos pasos..."`, `"El nombre de usuario..."`, `"El motivo de inactivación..."`, `"El correo electrónico..."`).

#### D. Issue #15 — Invalidación Inmediata y Redirección Obligatoria a `/login` por Sesión Caducada
- **Causa raíz identificada en diagnóstico:**
  1. `HttpClient` en `Vogel.Client/Program.cs` no posee un interceptor HTTP (`DelegatingHandler`) que reaccione a respuestas `401 Unauthorized` del BFF; los servicios de estado (`AdmPrivStateService`, `AdmRoleStateService`, `AdmUserStateService`, `AdmSystemStateService`, etc.) se limitan a mostrar `"Sesión inválida o expirada."` en un banner de error mientras `SessionState.IsAuthenticated` permanece `true`, el token vencido sigue en `sessionStorage` y la caché TTL (`10s`) de `SessionValidationService` sigue marcando la sesión como válida.
  2. `AuthGuardBase` no se suscribe a `SessionState.OnChange` ni reevalúa el estado cuando la sesión se invalida en caliente, permitiendo que el DOM del menú y de los módulos siga visible y navegable.
  3. `SessionController.Validate()` (`GET /api/session/validate`) solo validaba el token cuando `AuthProvider == "Api"` (omitiendo modo `Mock`) y `SessionValidationService.ValidateServerInstanceAsync()` no invalidaba de forma *fail-closed* cuando había usuario autenticado en cliente pero token ausente en almacenamiento.
- **Solución requerida en Frontend (`Vogel.Client`):**
  - **Interceptor global HTTP `401 Unauthorized` (`SessionExpirationHttpHandler : DelegatingHandler`):**
    - Registrado en el pipeline de `HttpClient` en `Vogel.Client/Program.cs` para todas las peticiones salientes hacia el BFF.
    - Ante cualquier respuesta `401 Unauthorized` en endpoints protegidos (excluyendo explícitamente `api/auth/login` y `api/auth/logout` para no interferir con errores de credenciales inválidas ni con el flujo de cierre voluntario):
      1. Invoca una invalidación centralizada (*idempotente y thread-safe*) en `ISessionValidationService.HandleSessionExpiredAsync()` que invalida de inmediato la caché TTL interna (`_lastResult = false`, `_lastCheckedUtc = DateTime.MinValue`), elimina `vogel_server_session_marker`, `vogel_user_session` y `vogel_backend_token` de `ISecureSessionStorageService` y ejecuta `SessionState.ClearUser()`.
      2. Redirige inmediatamente a `/login?reason=expired` (`NavigationManager.NavigateTo("/login?reason=expired", replace: true)`), evitando bucles si ya se encuentra en `/login`.
  - **Endurecimiento reactivo de `AuthGuard` (`AuthGuard.razor` y `AuthGuard.razor.cs`):**
    - Suscribirse a `SessionState.OnChange` (implementando `IDisposable`): si en cualquier momento `SessionState.IsAuthenticated` pasa a `false` estando en una ruta protegida, marcar `_ready = false`, desmontar inmediatamente `@ChildContent` del DOM y redirigir a `/login` (`replace: true`).
    - En `AuthGuard.razor`, condicionar el renderizado con `@if (_ready && (_isPublicPage || SessionState.IsAuthenticated))` para asegurar exclusión inmediata del DOM ante expiración de sesión.
    - En cada navegación entre rutas protegidas, asegurar que `SessionValidationService.EnsureValidAsync()` valide correctamente y que no se omita la validación por concurrencia (`_checking`).
  - **Validación *fail-closed* de ausencia de token en `SessionValidationService`:**
    - Si `SessionState.IsAuthenticated` es `true` o existe `vogel_user_session` en almacenamiento pero `vogel_backend_token` está ausente o vacío, invalidar inmediatamente la sesión (`ClearSessionAsync()` + retornar `false`) sin depender del servidor.
    - Si `/api/session/validate` devuelve `401` o cualquier código no exitoso, ejecutar `ClearSessionAsync()` (además de marcar `_lastResult = false`).
  - **Feedback limpio en `LoginView` (`#11` + `#15`):**
    - Cuando el usuario llegue a `/login?reason=expired`, mostrar un aviso claro y en lenguaje natural: `"Tu sesión ha caducado. Por favor, inicia sesión nuevamente."` (sin nombres técnicos ni detalles de token/JWT).
- **Solución requerida en Backend BFF (`Vogel.Server`):**
  - **Paridad `Api`/`Mock` y desacoplamiento en `SessionController.Validate()`:**
    - Eliminar el chequeo acoplado `AuthProvider == "Api"` en `SessionController.cs`: siempre que el request incluya token (`Authorization: Bearer` o `X-Session-Token`) y exista `_authProviderService`, validar la vigencia del token a través de `IAuthProviderService.GetPrivilegesAsync(token)` tanto en modo `Api` como en modo `Mock`, devolviendo `Valid = false` si el token es rechazado (`401`/`403` o `!Success`).

### 2.2 Fuera de Alcance
- Modificación de cualquier archivo en `F:\LABORATORIO\2026\MICROID` (estricto modo solo lectura).
- Pantallas de asignación de relaciones (`role ↔ privilege`, `user ↔ role`, `user ↔ multiple systems`).
- Reasignación de `id_system` en edición de Roles o Privilegios existentes (inmutable en MicroID).

---

## 3. Diseño de Seguridad de la Información (InfoSec)

1. **OWASP A01 — Broken Access Control (Doble Nivel Administrativo *Fail-Closed*):**
   - **Nivel 1 (`IsMicroIdSystemAdmin`):** rol activo administrador en sistema base `MICROID` (`id_system = 1`) → requerido para `/admsec/system` (`/api/systems`) y para habilitar la selección multi-sistema (`idSystem != SystemNumericId`) en `Roles`, `Privilegios` y `Usuarios`.
   - **Nivel 2 (`IsSystemAdmin`):** rol activo administrador en el sistema configurado (`SystemNumericId`) → requerido para `/admsec/priv` (`/api/privileges`), `/admsec/role` (`/api/roles`) y `/admsec/user` (`/api/users`).
   - En ambos niveles se mantiene la **triple barrera**: filtrado en BFF Auth (`/api/auth/login`, `/api/auth/privileges`) + exclusión estricta en DOM (`@if`, prohibido CSS `display:none`/`hidden`) + validación en servidor (`403 Forbidden`) en todos los endpoints.
2. **Prevención Anti-BOLA / IDOR en Selección Multi-Sistema (Issue #12):**
   - Si un usuario con `IsSystemAdmin == true` pero `IsMicroIdSystemAdmin == false` envía un `idSystem` diferente al configurado (`SystemNumericId`) en query string o payload JSON de `RolesController`, `PrivilegesController` o `UsersController`, el BFF rechaza la solicitud con **`403 Forbidden`** (nunca confía en `idSystem` del cliente sin verificar `IsMicroIdSystemAdminAsync` en servidor).
   - Incluso cuando `IsMicroIdSystemAdmin == true`, el `effectiveSystemId` validado debe ser `> 0` y existir como sistema activo en MicroID/Mock; además, al cargar `AdmPrivForm` o `AdmRoleForm` en edición, los registros se validan contra el `effectiveSystemId` correspondiente.
3. **Minimización de Divulgación de Esquema Interno (Issue #11 / CWE-209):**
   - Ninguna vista, etiqueta, placeholder, tooltip, cabecera de tabla ni mensaje de validación/error dirigido al usuario final debe exponer nombres físicos de columnas de base de datos ni valores literales internos del esquema (`is_admin`, `id_parent`, `del_description`, `sysauth`, `codename`, `allow_self_registration`, `status = 'A'`, etc.).
4. **Control Estricto de Ciclo de Vida y Expiración de Sesión (Issue #15 / OWASP A07 / NIST SP 800-63B):**
   - Toda respuesta `401 Unauthorized` en endpoints protegidos del BFF o resultado `Valid = false` en `/api/session/validate` debe destruir de inmediato la sesión en cliente (`SessionState` + `sessionStorage` + caché TTL de validación), desmontar del DOM cualquier vista/menú protegido (`AuthGuard`) y forzar navegación a `/login` (*fail-closed*), eliminando cualquier ventana residual donde el usuario pueda seguir interactuando con opciones del sistema tras expirar la sesión.
   - `SessionController` permanece 100% agnóstico al proveedor (`Api` y `Mock`) al delegar la vigencia del token en `IAuthProviderService`.
5. **Auditoría Obligatoria:** Revisión formal de `vogel-infosec-guardian` antes de QA End-to-End y Pull Request.

---

## 4. Criterios de Aceptación

| ID | Issue | Criterio de Aceptación |
|---|---|---|
| **CA-01** | `#11` | **Cero exposición de campos/valores técnicos en UI:** Ninguna pantalla, tabla, filtro, formulario, tooltip o mensaje de validación de `AdmSystem`, `AdmPriv`, `AdmRole` o `AdmUser` muestra nombres internos de campos/columnas ni valores crudos (`is_admin = true`, `id_parent`, `ID_PARENT`, `del_description`, `codename`, `username`, `sysauth`, `allow_self_registration`, `self`, `NO`, etc.). |
| **CA-02** | `#13` | **Exclusividad en Menú y DOM para Administradores:** Un usuario autenticado sin rol activo administrador en el sistema logueado —aun teniendo asignados los privilegios `/admsec/priv`, `/admsec/role` y/o `/admsec/user`— no ve esas opciones en `MainMenu` ni `SecondaryMenu`, y al navegar directamente a sus URLs es redirigido sin renderizar el módulo ni invocar al API. |
| **CA-03** | `#13` | **Exclusividad en BFF para Administradores:** Cualquier llamada a los endpoints de `/api/privileges`, `/api/roles` y `/api/users` por un usuario sin rol activo administrador en el sistema configurado responde **`403 Forbidden`** (y `/api/systems` continúa restringido exclusivamente a administradores de `MICROID`). |
| **CA-04** | `#12` | **Selector de Sistema para Administrador de MicroID en Formulario y Filtro:** Un usuario con `IsMicroIdSystemAdmin == true` visualiza el selector desplegable de sistemas activos en el área de Sistema de los formularios de creación de `AdmRole`, `AdmPriv` y `AdmUser` (y en el filtro de cada módulo), pudiendo crear, listar, consultar, editar, inactivar y reactivar registros en el sistema seleccionado (actualizando dinámicamente los privilegios padre en `AdmPrivForm`). |
| **CA-05** | `#12` | **Campo Sistema no editable y anti-BOLA para No-Administrador de MicroID:** Un usuario administrador de un sistema distinto a `MICROID` (`IsSystemAdmin == true` y `IsMicroIdSystemAdmin == false`) no ve ningún selector de sistema en el DOM; en el área de Sistema del formulario visualiza un campo de texto no editable con el sistema donde inició sesión, y el BFF rechaza con `403 Forbidden` cualquier intento de operar sobre otro `idSystem`. |
| **CA-06** | `#11,#12,#13,#15` | **Compatibilidad Dual `Api`/`Mock` y Desacoplamiento:** Todos los controladores (incluyendo `SessionController`) permanecen desacoplados de `MicroId*`/`Mock*`, sin URLs hardcodeadas ni listas estáticas de administradores en `appsettings.json`, funcionando íntegramente en modo `Api` (contra MicroID real usando `POST /user/listrole`) y en modo `Mock`. |
| **CA-07** | `#11,#12,#13,#15` | **Calidad, InfoSec y QA:** `dotnet build Vogel.slnx` (`0` errores, `0` advertencias), `dotnet test Vogel.slnx --no-build` (`100%` superadas), dictamen aprobado de `vogel-infosec-guardian` y verificación QA End-to-End exitosa de `vogel-qa-verifier` en modos `Mock` y `Api`. |
| **CA-08** | `#15` | **Expulsión Inmediata a `/login` por Sesión Caducada:** Ante cualquier respuesta `401 Unauthorized` de un endpoint protegido del BFF o token inválido/ausente detectado por `/api/session/validate` (tanto en modo `Api` como `Mock`), el cliente limpia de inmediato `SessionState`, `sessionStorage` y caché TTL, desmonta del DOM cualquier vista/menú protegido y redirige automáticamente a `/login?reason=expired` mostrando un mensaje claro al usuario, sin permitir acceder ni navegar por ninguna opción del sistema. |
