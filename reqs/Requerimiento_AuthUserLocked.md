# Requerimiento Funcional y Técnico: Manejo del Estado de Bloqueo de Usuario (`locked`) en Autenticación (`AuthUserLocked`)

| Atributo | Detalle |
| :--- | :--- |
| **Proyecto** | `VogelTestMicroID` (`.NET 10` — `Vogel.Shared`, `Vogel.Server`, `Vogel.Client`, `Vogel.Tests`) |
| **Rama Git** | `auth-user-locked` |
| **Fecha** | 2026-12-04 |
| **Estado** | En revisión para aprobación |
| **Autor** | `vogel-req-analyst` |
| **Integración MicroID** | Rama `user-locked-state` (`app_user.locked`, `ERR_USER_LOCKED`, `POST /user/changepw` con `username`) |

---

## 1. Propósito y Contexto

En MicroID se ha habilitado el campo `locked` (`VARCHAR(1) NOT NULL DEFAULT 'N'`) en la entidad `app_user` para controlar el estado de bloqueo de los usuarios durante la autenticación y operación:

- **`'N'` (Sin bloqueo):** El usuario puede iniciar sesión y operar normalmente según sus privilegios asignados.
- **`'P'` (Bloqueado por pendiente de cambio de clave):** Asignado automáticamente al crear usuarios con autenticación local (`sysauth = 'self'`). Al autenticarse con su contraseña temporal/inicial, MicroID entrega un JWT restringido con `locked: "P"` y `privileges: []`, bloqueando todos los endpoints protegidos (`403 ERR_USER_LOCKED`) **excepto `POST /user/changepw`** sobre el propio usuario. Al completar el cambio de contraseña, MicroID actualiza automáticamente `locked` a `'N'`.
- **`'S'` (Bloqueado por seguridad):** Restricción total. MicroID rechaza tanto `POST /login` como cualquier endpoint autenticado (incluido `POST /auth` y `POST /user/changepw`) con `403 ERR_USER_LOCKED`.

`VogelTestMicroID` debe actualizar sus procesos de autenticación, validación de sesión y cambio de contraseña —tanto en modo `AuthProvider = "Api"` (MicroID) como en modo `AuthProvider = "Mock"`— para soportar integralmente esta máquina de estados, sin exponer ni editar `locked` en el módulo de administración de usuarios (`AdmUser`).

---

## 2. Alcance

### 2.1 Incluido
1. **Contratos compartidos (`Vogel.Shared`):**
   - Catálogo de constantes de estado de bloqueo (`UserLockStatus`: `None = "N"`, `PendingPasswordChange = "P"`, `Security = "S"`).
   - Incorporar propiedad `Locked` (por defecto `"N"`) y propiedades de conveniencia (`IsPendingPasswordChange`, `IsSecurityLocked`) en el modelo de sesión `User`.
   - Actualizar `MockDataService` / `IMockDataService` para soportar usuarios mock con estados `locked = 'N'`, `'P'` y `'S'`, así como transición `'P' -> 'N'` y actualización de clave al ejecutar cambio de contraseña en modo Mock.
2. **Backend BFF (`Vogel.Server`):**
   - **Modelos y códigos MicroID:**
     - Agregar `MicroIdResponseCodes.UserLocked = "ERR_USER_LOCKED"`.
     - Agregar `locked` a `MicroIdLoginResponse`, `UserDetailResponse`, `MicroIdCreateUserResponse` y `MicroIdChangePasswordResponse`.
     - Actualizar `MicroIdChangePasswordRequest` al contrato vigente de MicroID: reemplazar `id_user` por `username` (`[JsonPropertyName("username")]`).
   - **`MicroIdAuthService` (`AuthProvider = "Api"`):**
     - `LoginAsync`:
       - Si MicroID rechaza con `403 ERR_USER_LOCKED` (`locked == 'S'`), retornar `403 Forbidden` con mensaje claro y controlado: *"El usuario se encuentra bloqueado por seguridad. Contacte al administrador del sistema."*
       - Si MicroID responde `200 SUCCESS` con `locked == 'P'`: **no** rechazar por `privileges: []`, **no** invocar `/user/get` ni los servicios de autorización de administrador de sistema (`IsMicroIdSystemAdmin = false`, `IsSystemAdmin = false` — fail-closed), y retornar `200 OK` con `User` en estado restringido (`Locked = "P"`, `AllowPasswordChange = true`, `TypeAuthentication = "INTERNA"`, `Privileges = []`) junto con las cabeceras de token de sesión.
       - Si `locked == 'N'` (o vacío/nulo por retrocompatibilidad), mantener el flujo completo actual (validación de privilegios no vacíos, verificación admin, enriquecimiento vía `/user/get`).
     - `ChangePasswordAsync`:
       - Eliminar la llamada previa a `POST /user/get` (que está bloqueada con `403 ERR_USER_LOCKED` cuando `locked == 'P'`).
       - Mantener la protección anti-BOLA/IDOR extrayendo `username` exclusivamente desde los claims del JWT Bearer (`ExtractUsernameFromJwt`) y enviándolo en `MicroIdChangePasswordRequest.Username` hacia `POST /user/changepw`.
       - Mapear `ERR_USER_LOCKED` a `403 Forbidden` con mensaje controlado.
       - Propagar `locked` en `ChangePasswordResponseDto` (opcional/informativo) o confirmar desbloqueo exitoso.
     - `GetPrivilegesAsync`:
       - Mapear `ERR_USER_LOCKED` a `403 Forbidden` con mensaje controlado.
   - **`MockAuthProviderService` (`AuthProvider = "Mock"`):**
     - Replicar fielmente las reglas de `'S'` (rechazar login con `403` y mensaje claro de bloqueo por seguridad; rechazar `GetPrivilegesAsync` y `ChangePasswordAsync` con `403`), `'P'` (permitir login con `Locked = "P"` y `Privileges = []`, rechazar `GetPrivilegesAsync` con `403`, exigir `CurrentPassword` válida en `ChangePasswordAsync`, actualizar clave y transicionar `Locked = "N"`), y `'N'` (comportamiento normal).
   - **Validación de sesión (`SessionController`):**
     - Mantener `GET api/session/validate` fail-closed para sesiones normales y bloqueadas por seguridad (`'S'`), y asegurar compatibilidad con el marcador de instancia para el flujo restringido de cambio obligatorio de clave (`'P'`) sin debilitar la seguridad de las rutas protegidas.
3. **Frontend Blazor (`Vogel.Client`):**
   - **`SessionState`:** Exponer `IsPendingPasswordChange` (`IsAuthenticated && CurrentUser?.IsPendingPasswordChange == true`).
   - **`AuthenticationService`:**
     - En `LoginAsync`: si `user.IsPendingPasswordChange` es `true`, establecer el marcador de instancia de servidor sin exigir validación contra `/auth` (ya que MicroID bloquea `/auth` en estado `'P'`), guardar el usuario restringido y su token cifrado en `SessionStorage`, y actualizar `SessionState`.
     - Mantener la sanitización de mensajes de error para `403` (`locked == 'S'`).
   - **`LoginView` / `LoginViewBase`:**
     - Si tras login exitoso `SessionState.IsPendingPasswordChange` es `true`, redirigir a `/change-password` (`replace: true`) en lugar de `/`.
     - Soportar parámetro de consulta `?reason=password-changed` para mostrar un aviso de éxito claro (*"Contraseña actualizada exitosamente. Inicia sesión con tu nueva contraseña."*).
     - Si el usuario está bloqueado por seguridad (`locked == 'S'`), mostrar el mensaje devuelto por el BFF (*"El usuario se encuentra bloqueado por seguridad. Contacte al administrador del sistema."*).
   - **`AuthGuard` / `AuthGuardBase`:**
     - Si `SessionState.IsAuthenticated && SessionState.IsPendingPasswordChange`:
       - Permitir **únicamente** la página `ChangePasswordView` (`/change-password`).
       - Redirigir forzosamente a `/change-password` (`replace: true`) cualquier intento de navegar a `/`, `/login`, `/admsec/*`, `/work/*` o cualquier otra ruta.
       - Omitir la llamada a `/auth` vía `EnsureValidAsync()` mientras esté en estado `'P'` (ya que MicroID rechaza `/auth` con `403 ERR_USER_LOCKED`), manteniendo la validación de presencia de token y `InactivityMonitor`.
   - **`MainLayout`:**
     - Cuando `SessionState.IsPendingPasswordChange` es `true`:
       - Evitar que el logotipo navegue hacia `/` (mantener en `/change-password` o sin acción de salida a inicio).
       - Ocultar el botón redundante `Cambiar Clave` del header.
       - Mantener visible el botón `Cierre de Sesión` para permitir abandonar el proceso en cualquier momento.
   - **`ChangePasswordView` / `ChangePasswordViewBase`:**
     - Cuando `SessionState.IsPendingPasswordChange` es `true`:
       - Mostrar un aviso/banner informativo indicando que el usuario tiene pendiente el cambio obligatorio de contraseña inicial antes de ingresar al sistema.
       - Ocultar el enlace `Cancelar` hacia `/` (reemplazarlo por acción `Cerrar Sesión` o solo dejar el botón `Cierre de Sesión` del header).
       - Al completar exitosamente el cambio de contraseña: invocar `AuthenticationService.LogoutAsync()` para cerrar limpiamente la sesión restringida y redirigir a `/login?reason=password-changed` (`replace: true`).
     - Cuando `SessionState.IsPendingPasswordChange` es `false` (`locked == 'N'`): conservar exactamente el comportamiento actual (enlace `Cancelar` → `/`, redirección a `/` al guardar).
   - **`SessionExpirationHttpHandler`:**
     - Evitar que un `401` devuelto por `api/auth/change-password` (por ejemplo, cuando el usuario ingresa una contraseña actual incorrecta) dispare el cierre automático de sesión hacia `/login?reason=expired`; el error debe mostrarse en el formulario `ChangePasswordView`.
4. **Pruebas automatizadas (`Vogel.Tests`):**
   - Pruebas unitarias y de integración BFF (modo `Api` con `IMicroIdApiClient` mockeado y modo `Mock`) cubriendo todos los estados `'N'`, `'P'`, `'S'` y la actualización del contrato `/user/changepw` con `username`.
   - Pruebas bUnit/de estado en `Vogel.Client` cubriendo redirección a `/change-password`, bloqueo de rutas en `AuthGuard`, renderizado en `ChangePasswordView` y `MainLayout`, y cierre de sesión + redirección a `/login?reason=password-changed`.
5. **Auditoría InfoSec (`vogel-infosec-guardian`) y QA End-to-End (`vogel-qa-verifier`).**

### 2.2 Fuera de Alcance
- **Módulo `AdmUser` (`AdmUserForm`, `AdmUserCapture`, `AdmUserList`, `AdmUserFilter`, `AdmUserInfo`):** Por definición explícita del requerimiento, el campo `locked` **no se edita ni aparece en ninguna vista** del módulo de administración de usuarios (ni formulario, ni listado, ni filtros).
- Desbloqueo administrativo manual de usuarios con `locked = 'S'` o bloqueo automático por reintentos fallidos (no existen endpoints en MicroID en este alcance).
- Cambios en `F:\LABORATORIO\2026\MICROID` (el repositorio MicroID ya fue actualizado y es de estricto modo solo lectura desde este flujo).
- Flujos de recuperación de contraseña por correo/OTP (`verification_code`).

---

## 3. Máquina de Estados y Comportamiento por Estado (`locked`)

| Estado `locked` | Significado | `POST api/auth/login` (BFF) | Navegación y UI (`Vogel.Client`) | `POST api/auth/change-password` | `GET api/auth/privileges` / demás APIs |
| :---: | :--- | :--- | :--- | :--- | :--- |
| **`'N'`** *(o nulo/vacío)* | Sin bloqueo | `200 OK` con `User` completo (`Locked = "N"`) y privilegios consolidados | Redirige a `/`. Operación normal según RBAC | Permitido si `AllowPasswordChange = true`; al guardar redirige a `/` | Permitido según JWT y RBAC |
| **`'P'`** | Pendiente cambio de clave inicial | `200 OK` con `User` restringido (`Locked = "P"`, `Privileges = []`, `IsSystemAdmin = false`, `IsMicroIdSystemAdmin = false`) y token Bearer | Redirige obligatoriamente a `/change-password`. `AuthGuard` bloquea cualquier otra ruta. Banner informativo, sin botón `Cancelar` a `/`, solo `Cierre de Sesión` | Permitido **solo sobre el propio `username` del JWT** con `CurrentPassword` obligatoria. Al completar: `LogoutAsync()` y redirige a `/login?reason=password-changed` | **Bloqueado (`403 Forbidden`)** en MicroID y en modo Mock |
| **`'S'`** | Bloqueado por seguridad | **Rechazado (`403 Forbidden`)** sin emitir token ni sesión. Mensaje: *"El usuario se encuentra bloqueado por seguridad. Contacte al administrador del sistema."* | Permanece en `/login` mostrando el mensaje de bloqueo | **Bloqueado (`403 Forbidden`)** | **Bloqueado (`403 Forbidden`)** |

---

## 4. Contratos BFF ↔ MicroID Verificados

Todos los contratos contra MicroID se verificaron en modo solo lectura sobre `F:\LABORATORIO\2026\MICROID` (rama `user-locked-state`):

### 4.1 Nuevo Código de Error Oficial (`MicroIdResponseCodes`)
- `public const string UserLocked = "ERR_USER_LOCKED";` (HTTP `403 Forbidden`).

### 4.2 `POST /login` (MicroID)
- **Response (`MicroIdLoginResponse`):**
  ```json
  {
    "code": "SUCCESS",
    "message": "Operación ejecutada exitosamente",
    "data": {
      "token": "<jwt_access_token>",
      "refresh_token": "<jwt_refresh_token>",
      "locked": "P",
      "privileges": []
    }
  }
  ```
- **Error `locked = 'S'`:** HTTP `403`, `code: "ERR_USER_LOCKED"`, `data: null`.

### 4.3 `POST /user/changepw` (MicroID — Contrato Actualizado)
- **Request (`MicroIdChangePasswordRequest`):**
  ```json
  {
    "data": {
      "username": "jdoe",
      "current_password": "<clave_actual_o_temporal>",
      "verification_code": null,
      "new_password": "<nueva_clave>"
    }
  }
  ```
  - **Nota crítica:** MicroID ya **no** recibe `id_user`; recibe `username`. En `Vogel.Server`, `username` se obtiene exclusivamente desde el token Bearer autenticado (`ExtractUsernameFromJwt`), previniendo BOLA/IDOR sin necesidad de invocar `POST /user/get`.
- **Response (`MicroIdChangePasswordResponse`):**
  ```json
  {
    "code": "SUCCESS",
    "message": "Operación ejecutada exitosamente",
    "data": {
      "id_user": 15,
      "password_updated_in_idp": true,
      "locked": "N",
      "date_modification": "2026-12-04T20:05:00Z"
    }
  }
  ```
- **Errores esperados de MicroID en `/user/changepw`:**
  - `400 ERR_INVALID_PAYLOAD`: `username`, `new_password` o `current_password` (en estado `'P'`) faltantes.
  - `401 ERR_AUTH_FAILED`: `current_password` incorrecta o token inválido.
  - `403 ERR_USER_LOCKED`: usuario en `'S'` o intento de cambiar contraseña de otro usuario estando en `'P'`.
  - `422 ERR_PASSWORD_POLICY`: nueva contraseña no cumple política del IdP (se mapea a `400 BadRequest` hacia el cliente con mensaje amigable).
  - `422 ERR_INCOMPATIBLE_SYSAUTH`: usuario no es `sysauth = 'self'`.

### 4.4 Contratos BFF (`Vogel.Server` ↔ `Vogel.Client`)
- `POST api/auth/login` → `LoginResponseDto`:
  - `200 OK` con `User.Locked = "N"` o `"P"`.
  - `403 Forbidden` con `{ Success = false, Message = "El usuario se encuentra bloqueado por seguridad. Contacte al administrador del sistema." }` cuando `locked == "S"`.
- `POST api/auth/change-password` → `ChangePasswordResponseDto`:
  - Sin cambios destructivos en `ChangePasswordRequestDto` (el cliente no envía `username`; el BFF lo deriva del token Bearer).
  - Retorna `200 OK` con `{ Success = true, Message = "Contraseña actualizada exitosamente." }` y los códigos de error mapeados (`400`, `401`, `403`, `502`).
- `GET api/session/validate`:
  - Sin token: retorna `Valid = true` con `ServerStartUtc`, `InstanceId`, `TtlSeconds` e `InactivityTimeoutMinutes` (comportamiento actual que permite establecer el marcador de instancia).
  - Con token: valida contra `_authProviderService.GetPrivilegesAsync(token)`. Para usuarios `'N'` retorna `Valid = true`; para tokens expirados o usuarios `'S'`/`'P'` que intenten validar privilegios de sesión completa, retorna `Valid = false` (fail-closed).

---

## 5. Requisitos de Seguridad de la Información (InfoSec)

1. **Principio Fail-Closed en estado `'P'`:**
   - Durante una sesión con `locked = 'P'`, `User.Privileges` debe ser siempre lista vacía (`[]`), `IsMicroIdSystemAdmin = false` e `IsSystemAdmin = false`.
   - En `Vogel.Client`, `AuthGuard` debe bloquear estrictamente el renderizado de cualquier vista distinta a `ChangePasswordView`, impidiendo navegación directa por URL a `/` o a módulos administrativos (`/admsec/*`, `/work/*`).
   - En `Vogel.Server` (tanto `Api` vía MicroID como `Mock`), cualquier petición distinta a `change-password` y `logout` debe rechazarse con `403 Forbidden`.
2. **Prevención de BOLA / IDOR en `POST api/auth/change-password`:**
   - El `username` enviado a MicroID (`POST /user/changepw`) o usado en `MockAuthProviderService` debe derivarse **exclusivamente** del token de sesión Bearer validado en el servidor (nunca del cuerpo JSON del cliente).
3. **Cero exposición de credenciales y sanitización de logs (OWASP A09):**
   - Nunca registrar `CurrentPassword`, `NewPassword`, tokens JWT ni payloads sensibles en logs del servidor ni del cliente.
   - Sanitizar `username` contra Log Forging (`\r`, `\n`) en todos los registros.
4. **Cierre limpio de sesión restringida tras cambio exitoso (`'P' -> 'N'`):**
   - Al completar el cambio obligatorio de contraseña, el cliente debe ejecutar `LogoutAsync()` (revocar/notificar al BFF, limpiar `SessionStorage` cifrado y limpiar `SessionState`) y exigir un nuevo inicio de sesión con la nueva contraseña para obtener un token fresco y sus privilegios efectivos.
5. **Control de mensajes de error (sin filtración interna):**
   - Para `locked = 'S'`, retornar el mensaje de negocio aprobado (*"El usuario se encuentra bloqueado por seguridad. Contacte al administrador del sistema."*) sin exponer stack traces, detalles de PostgreSQL ni errores crudos de Keycloak.
6. **Validación de `CurrentPassword` en estado `'P'`:**
   - Tanto en `Vogel.Client`, `MicroIdAuthService` y `MockAuthProviderService`, la contraseña actual/temporal es obligatoria para completar el cambio.
7. **Revisión obligatoria por `vogel-infosec-guardian`:**
   - Antes de cerrar el requerimiento y pasar a QA E2E, todos los cambios en `Vogel.Shared`, `Vogel.Server` y `Vogel.Client` deben obtener dictamen **APROBADO** del agente `vogel-infosec-guardian`.

---

## 6. Criterios de Aceptación

| ID | Criterio de Aceptación |
| :---: | :--- |
| **CA-01** | **Bloqueo por seguridad (`locked = 'S'`) en Login (`Api` y `Mock`):** Al intentar iniciar sesión con un usuario con `locked = 'S'`, el BFF retorna `403 Forbidden` sin emitir token ni sesión, y `LoginView` muestra el mensaje *"El usuario se encuentra bloqueado por seguridad. Contacte al administrador del sistema."* |
| **CA-02** | **Login con cambio de clave pendiente (`locked = 'P'`) en `Api` y `Mock`:** Al iniciar sesión con un usuario con `locked = 'P'` y contraseña temporal correcta, el BFF retorna `200 OK` con `User.Locked = "P"`, `User.Privileges = []`, `IsSystemAdmin = false`, `IsMicroIdSystemAdmin = false` y token Bearer; `LoginView` redirige automáticamente a `/change-password` (no a `/`). |
| **CA-03** | **Restricción estricta de navegación en estado `'P'`:** Mientras la sesión esté en `locked = 'P'`, `AuthGuard` impide acceder a `/`, `/login`, `/admsec/*`, `/work/*` o cualquier otra ruta, redirigiendo siempre a `/change-password`. En `MainLayout` no existe salida hacia `/` y solo permanece habilitada la opción de `Cierre de Sesión`. |
| **CA-04** | **UX de `ChangePasswordView` en estado `'P'`:** La vista muestra un aviso claro de cambio obligatorio de contraseña inicial, oculta el botón `Cancelar` hacia `/` y valida contraseña actual, nueva contraseña y confirmación. Si la contraseña actual es incorrecta (`401`), muestra el error en el formulario **sin** expulsar al usuario al `/login?reason=expired`. |
| **CA-05** | **Contrato actualizado `POST /user/changepw` con `username` en `MicroIdAuthService`:** `MicroIdAuthService.ChangePasswordAsync` envía `{ "username": "<desde_jwt>", "current_password", "verification_code", "new_password" }` directamente a `POST /user/changepw` **sin** invocar `POST /user/get`, funcionando tanto para `locked = 'P'` como para `locked = 'N'`. |
| **CA-06** | **Desbloqueo `'P' -> 'N'` y flujo post-cambio:** Al completar exitosamente el cambio de contraseña para un usuario en estado `'P'`, el cliente cierra la sesión restringida (`LogoutAsync`) y redirige a `/login?reason=password-changed`, donde `LoginView` muestra un aviso de éxito claro (*"Contraseña actualizada exitosamente. Inicia sesión con tu nueva contraseña."*). |
| **CA-07** | **Re-login tras desbloqueo (`'P' -> 'N'`):** Tras el cambio de contraseña, el usuario puede iniciar sesión con su nueva contraseña, recibiendo `locked = 'N'` y sus privilegios consolidados normalmente, accediendo a `/`. |
| **CA-08** | **Operación normal (`locked = 'N'`) sin regresión:** Un usuario con `locked = 'N'` inicia sesión normalmente en `/`, puede usar `Cambiar Clave` voluntariamente (conservando el botón `Cancelar` → `/` y la redirección a `/` al guardar), y la validación de sesión en `AuthGuard` / `SessionController` sigue operativa. |
| **CA-09** | **Paridad en modo `AuthProvider = "Mock"`:** `MockDataService` y `MockAuthProviderService` soportan usuarios con `locked = 'N'`, `'P'` y `'S'`, bloquean `GetPrivilegesAsync` con `403` para `'P'` y `'S'`, validan `CurrentPassword` y actualizan la clave + transicionan `'P' -> 'N'` al ejecutar `ChangePasswordAsync`. |
| **CA-10** | **Aislamiento del módulo `AdmUser`:** El campo `locked` no se agrega, no se edita ni aparece en ninguna vista de administración de usuarios (`AdmUserForm`, `AdmUserCapture`, `AdmUserList`, `AdmUserFilter`, `AdmUserInfo`). |
| **CA-11** | **Calidad y Seguridad:** La solución compila sin errores ni warnings nuevos, toda la suite `dotnet test` pasa al 100%, `vogel-infosec-guardian` emite dictamen **APROBADO** y `vogel-qa-verifier` certifica el flujo E2E (incluyendo integración real con MicroID y modo Mock). |
