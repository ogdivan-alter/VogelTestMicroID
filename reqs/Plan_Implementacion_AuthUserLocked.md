# Plan de Implementación: Manejo del Estado de Bloqueo de Usuario (`locked`) en Autenticación (`AuthUserLocked`)

| Atributo | Detalle |
| :--- | :--- |
| **Proyecto** | `VogelTestMicroID` |
| **Rama Git** | `auth-user-locked` |
| **Requerimiento** | [Requerimiento_AuthUserLocked.md](file:///f:/LABORATORIO/2026/VogelTestMicroID/reqs/Requerimiento_AuthUserLocked.md) |
| **Fecha** | 2026-12-04 |
| **Estado General** | Fases 1–6 completadas (InfoSec APROBADO, QA E2E completado; listo para Fase 7) |

---

## Tablero de Seguimiento General

| Fase | Descripción | Agente Responsable | Estado |
| :---: | :--- | :--- | :---: |
| **Fase 0** | Levantamiento, verificación de contratos MicroID y documentación en `reqs/` | `vogel-req-analyst` | Completada |
| **Fase 1** | Contratos compartidos (`Vogel.Shared`) y datos Mock (`MockDataService`) | `vogel-bff-integration` | Completada |
| **Fase 2** | Integración BFF (`Vogel.Server`): `MicroIdAuthService`, `MockAuthProviderService`, modelos MicroID y `SessionController` | `vogel-bff-integration` | Completada |
| **Fase 3** | Frontend Blazor (`Vogel.Client`): `SessionState`, `AuthenticationService`, `LoginView`, `AuthGuard`, `MainLayout`, `ChangePasswordView` y `SessionExpirationHttpHandler` | `vogel-blazor-client` | Completada |
| **Fase 4** | Pruebas automatizadas unitarias, BFF y bUnit (`Vogel.Tests`) | `vogel-bff-integration` / `vogel-blazor-client` | Completada |
| **Fase 5** | Auditoría de Seguridad de la Información (InfoSec) | `vogel-infosec-guardian` | Completada |
| **Fase 6** | Verificación QA End-to-End (compilación, tests, flujo real con MicroID y modo Mock) | `vogel-qa-verifier` | Completada |
| **Fase 7** | Archivo en `VogelTestMicroID-Docs`, limpieza de `reqs/` y apertura de PR hacia `main` | `vogel-req-analyst` | Pendiente |

---

## Detalle de Fases y Tareas Verificables

### Fase 1: Contratos Compartidos (`Vogel.Shared`)
- [x] **T1.1** Crear catálogo `UserLockStatus` en `Vogel.Shared/Enums/` (o `Vogel.Shared/Models/`) con constantes `None = "N"`, `PendingPasswordChange = "P"` y `Security = "S"`, más helpers de evaluación (`IsPendingPasswordChange`, `IsSecurityLocked`, `Normalize`).
- [x] **T1.2** Actualizar `Vogel.Shared/Models/User.cs` agregando `public string Locked { get; set; } = UserLockStatus.None;` y propiedades de solo lectura `IsPendingPasswordChange` e `IsSecurityLocked` (sin serialización redundante si aplica).
- [x] **T1.3** Actualizar `Vogel.Shared/Services/IMockDataService.cs` y `MockDataService.cs`:
  - Incluir usuarios semilla (o métodos de soporte) en estados `'N'`, `'P'` y `'S'` sin romper pruebas unitarias existentes.
  - Exponer método `ChangePasswordAsync(string username, string currentPassword, string newPassword)` (o equivalente) que valide `currentPassword`, rechace usuarios con `locked = 'S'`, actualice la contraseña en memoria y transicione `locked` de `'P'` a `'N'`.

### Fase 2: Integración BFF (`Vogel.Server`)
- [x] **T2.1** Actualizar `Vogel.Server/Models/MicroId/MicroIdEnvelope.cs` agregando `MicroIdResponseCodes.UserLocked = "ERR_USER_LOCKED"`.
- [x] **T2.2** Actualizar modelos MicroID:
  - `MicroIdAuthModels.cs`: agregar `[property: JsonPropertyName("locked")] string Locked = "N"` en `MicroIdLoginResponse`.
  - `MicroIdUserModels.cs`: agregar `Locked` en `UserDetailResponse`, `MicroIdCreateUserResponse` y `MicroIdChangePasswordResponse`; actualizar `MicroIdChangePasswordRequest` reemplazando `id_user` por `[property: JsonPropertyName("username")] string Username`.
- [x] **T2.3** Actualizar `Vogel.Server/Services/MicroId/MicroIdAuthService.cs`:
  - En `LoginAsync`:
    - Mapear `ERR_USER_LOCKED` en `MapLoginError` a `403 Forbidden` con mensaje *"El usuario se encuentra bloqueado por seguridad. Contacte al administrador del sistema."*
    - Si `loginResult.Data.Locked` es `'P'`, retornar `200 OK` con `User` en estado restringido (`Locked = "P"`, `Privileges = []`, `AllowPasswordChange = true`, `TypeAuthentication = "INTERNA"`, `IsMicroIdSystemAdmin = false`, `IsSystemAdmin = false`) sin invocar `/user/get` ni servicios de autorización admin.
    - Para `locked = 'N'` (o vacío), conservar flujo completo y asignar `User.Locked = UserLockStatus.None`.
  - En `ChangePasswordAsync`:
    - Eliminar la llamada previa a `POST /user/get`.
    - Derivar `username` exclusivamente del JWT (`ExtractUsernameFromJwt`) y enviarlo en `MicroIdChangePasswordRequest(Username: username, ...)`.
    - Mapear `ERR_USER_LOCKED` en `MapChangePasswordError` a `403 Forbidden` con mensaje controlado.
  - En `GetPrivilegesAsync`:
    - Mapear `ERR_USER_LOCKED` en `MapError` a `403 Forbidden`.
- [x] **T2.4** Actualizar `Vogel.Server/Services/MockAuthProviderService.cs`:
  - En `LoginAsync`: si el usuario tiene `locked == 'S'`, rechazar con `403 Forbidden` y mensaje *"El usuario se encuentra bloqueado por seguridad. Contacte al administrador del sistema."* Si tiene `locked == 'P'`, registrar sesión restringida en `MockSessionStore` y retornar `User` con `Locked = "P"`, `Privileges = []`, `IsSystemAdmin = false`, `IsMicroIdSystemAdmin = false`.
  - En `GetPrivilegesAsync`: si el usuario de la sesión tiene `locked == 'P'` o `'S'`, rechazar con `403 Forbidden` (`ERR_USER_LOCKED` equivalente).
  - En `ChangePasswordAsync`: validar token de sesión en `MockSessionStore`, derivar `username` de la sesión, rechazar con `403` si `locked == 'S'`, exigir `CurrentPassword` y delegar actualización + transición `'P' -> 'N'` a `IMockDataService`.
- [x] **T2.5** Revisar `Vogel.Server/Controllers/SessionController.cs` y `AuthController.cs` para confirmar que los códigos HTTP (`403`, `401`, `400`, `200`) y la validación de instancia sin token funcionen correctamente sin degradar la seguridad fail-closed.

### Fase 3: Frontend Blazor (`Vogel.Client`)
- [x] **T3.1** Actualizar `Vogel.Client/Services/SessionState.cs` agregando `public bool IsPendingPasswordChange => IsAuthenticated && _currentUser?.IsPendingPasswordChange == true;`.
- [x] **T3.2** Actualizar `Vogel.Client/Services/ISessionValidationService.cs`, `SessionValidationService.cs` y `AuthenticationService.cs`:
  - En `EstablishSessionAsync` (o sobrecarga `EstablishSessionAsync(bool skipTokenValidation = false)`): cuando el usuario recién autenticado está en estado `IsPendingPasswordChange`, obtener el marcador de servidor llamando a `GET api/session/validate` sin enviar el Bearer token (evitando que `/auth` devuelva `403 ERR_USER_LOCKED` e invalide el flujo obligatorio de cambio de clave).
  - Asegurar que `AuthenticationService.LoginAsync` preserve el mensaje de error de `403` (`locked == 'S'`) y persista correctamente el `User` con `Locked = "P"` y el token cifrado.
- [x] **T3.3** Actualizar `Vogel.Client/Services/SessionExpirationHttpHandler.cs`:
  - Excluir `api/auth/change-password` y `api/v1/auth/change-password` de la intercepción automática de `401` para que un error de contraseña actual incorrecta se muestre dentro de `ChangePasswordView` sin expulsar al usuario a `/login?reason=expired`.
- [x] **T3.4** Actualizar `Vogel.Client/Pages/Auth/LoginView.razor` y `LoginView.razor.cs`:
  - Tras login exitoso, si `SessionState.IsPendingPasswordChange` es `true`, navegar a `/change-password` (`replace: true`); en caso contrario, navegar a `/` (`replace: true`).
  - Detectar `?reason=password-changed` en `OnInitialized` y mostrar un aviso de éxito claro (*"Contraseña actualizada exitosamente. Inicia sesión con tu nueva contraseña."*).
- [x] **T3.5** Actualizar `Vogel.Client/Components/Auth/AuthGuard.razor.cs`:
  - Cuando `SessionState.IsAuthenticated && SessionState.IsPendingPasswordChange`:
    - Si `RouteData.PageType != typeof(ChangePasswordView)`, redirigir forzosamente a `/change-password` (`replace: true`) y mantener `_ready = false`.
    - Si `RouteData.PageType == typeof(ChangePasswordView)`, verificar presencia de token en `SessionStorage` y permitir renderizado sin exigir `EnsureValidAsync()` contra `/auth`.
- [x] **T3.6** Actualizar `Vogel.Client/Layout/MainLayout.razor` y `MainLayout.razor.cs`:
  - Cuando `SessionState.IsPendingPasswordChange` es `true`, deshabilitar navegación a `/` desde el logotipo/marca y ocultar el botón redundante `Cambiar Clave`, manteniendo visible `Cierre de Sesión`.
- [x] **T3.7** Actualizar `Vogel.Client/Pages/Auth/ChangePasswordView.razor` y `ChangePasswordView.razor.cs`:
  - Mostrar banner informativo de cambio obligatorio de contraseña inicial cuando `SessionState.IsPendingPasswordChange` es `true`.
  - Ocultar el enlace `Cancelar` hacia `/` cuando `SessionState.IsPendingPasswordChange` es `true` (ofreciendo en su lugar `Cerrar Sesión` o dejando el control en el header).
  - Tras cambio de contraseña exitoso: si el usuario estaba en `IsPendingPasswordChange`, invocar `AuthenticationService.LogoutAsync()` y navegar a `/login?reason=password-changed` (`replace: true`); si estaba en estado normal (`'N'`), conservar el comportamiento actual de redirección a `/`.
- [x] **T3.8** Verificar que ningún archivo de `AdmUser` (`AdmUserForm`, `AdmUserCapture`, `AdmUserList`, `AdmUserFilter`, `AdmUserInfo`) haya sido modificado ni exponga `locked`.

### Fase 4: Pruebas Automatizadas (`Vogel.Tests`)
- [x] **T4.1** Agregar pruebas unitarias de `MicroIdAuthService` (`Api`) cubriendo:
  - Login con `locked = 'S'` → `403` con mensaje esperado.
  - Login con `locked = 'P'` → `200` con `User.Locked = "P"`, `Privileges = []`, sin invocar `/user/get` ni servicios admin.
  - Login con `locked = 'N'` → comportamiento normal sin regresión.
  - `ChangePasswordAsync` enviando `username` (derivado del JWT) directamente a `POST /user/changepw` sin llamar a `POST /user/get`, incluyendo errores `ERR_USER_LOCKED`, `ERR_AUTH_FAILED` y `ERR_PASSWORD_POLICY`.
  - `GetPrivilegesAsync` con `ERR_USER_LOCKED` → `403`.
- [x] **T4.2** Agregar pruebas unitarias de `MockAuthProviderService` y `MockDataService` cubriendo `'S'`, `'P'` (login restringido, bloqueo de `GetPrivilegesAsync`, cambio de clave exitoso y transición `'P' -> 'N'`, y re-login posterior con privilegios) y `'N'`.
- [x] **T4.3** Agregar pruebas de cliente (`Vogel.Client` — `SessionState`, `AuthGuard`, `LoginView`, `ChangePasswordView`, `MainLayout`, `SessionExpirationHttpHandler`) cubriendo `CA-01` a `CA-08`.
- [x] **T4.4** Ejecutar `dotnet build` y `dotnet test` asegurando 100% de pruebas en verde y cero regresiones.

### Fase 5: Auditoría InfoSec (`vogel-infosec-guardian`)
- [x] **T5.1** Ejecutar revisión exhaustiva de seguridad sobre todos los cambios de la rama `auth-user-locked` (fail-closed en `'P'` y `'S'`, anti-BOLA/IDOR en `/change-password`, manejo de tokens y logs, ausencia de URLs hardcodeadas, `AuthGuard` y cierre limpio de sesión).
- [x] **T5.2** Corregir cualquier hallazgo bloqueante/alto/medio detectado hasta obtener dictamen **APROBADO**.

### Fase 6: Verificación QA End-to-End (`vogel-qa-verifier`)
- [x] **T6.1** Ejecutar verificación E2E contra `Vogel.Server` + `Vogel.Client` en modo `Api` (integrado con MicroID en rama `user-locked-state` o entorno disponible) y en modo `Mock`.
- [x] **T6.2** Certificar cada criterio de aceptación (`CA-01` a `CA-11`) documentando evidencia de ejecución.

### Fase 7: Cierre, Archivo en `VogelTestMicroID-Docs` y Pull Request
- [ ] **T7.1** Archivar `Requerimiento_AuthUserLocked.md`, `Plan_Implementacion_AuthUserLocked.md` (con todas las tareas marcadas) y `Cierre_RFC.md` en `VogelTestMicroID-Docs/rfc/rfc_YYYYMMDD_auth_user_locked/`, actualizando `README.md` y haciendo `commit` + `push` en el repo de docs.
- [ ] **T7.2** Eliminar los 2 documentos temporales de `reqs/` en la rama `auth-user-locked`, hacer `push` y abrir el Pull Request hacia `main`.

---

## Registro de Seguimiento

| Fecha | Fase | Nota |
| :--- | :---: | :--- |
| 2026-12-04 | Fase 0 | Rama `auth-user-locked` creada desde `main` (`9794f34`). Verificados contratos actualizados en MicroID (`user-locked-state`), incluyendo `POST /user/changepw` con `username`. Documentos generados en `reqs/` a la espera de aprobación del usuario. |
| 2026-12-04 | Fase 1 | Completada (`Vogel.Shared`): `UserLockStatus`, `User.Locked`, `IMockDataService`/`MockDataService` (`pending_pw_user`, `locked_user`, `ChangePasswordAsync`). Build 0 errores, 262/262 tests OK. |
| 2026-12-04 | Fase 2 | Completada (`Vogel.Server`): `ERR_USER_LOCKED`, modelos MicroID (`locked`, `username` en `MicroIdChangePasswordRequest`), `MicroIdAuthService` y `MockAuthProviderService` con estados `'N'`/`'P'`/`'S'`. Build 0 errores, 262/262 tests OK. |
| 2026-12-04 | Fase 3 | Completada (`Vogel.Client`): `SessionState`, `SessionValidationService`, `AuthenticationService`, `SessionExpirationHttpHandler`, `LoginView`, `AuthGuard`, `MainLayout`, `ChangePasswordView`. `AdmUser` intacto. Build 0 errores, 262/262 tests OK. |
| 2026-12-04 | Fase 4 | Completada (`Vogel.Tests`): +45 pruebas nuevas (`MicroIdAuthServiceLockedTests`, `MockAuthProviderLockedTests`, `AuthUserLockedClientTests`). Build 0 errores, 307/307 tests OK. |
| 2026-12-04 | Fase 5 | Completada (InfoSec **APROBADO**): remediados H-01 (Bearer token en `LogoutAsync` + revocación inmediata en `MockSessionStore` al pasar `'P'->'N'`), H-02 (whitelist estricta fail-closed) y H-03 (defensa en profundidad en `MockSystemAdminAuthorizationService`, `SessionState` y TTL de `SessionValidationService`). Build 0 errores, 315/315 tests OK. |
| 2026-12-04 | Fase 6 | Completada (QA E2E): build 0 errores/0 warnings, 315/315 tests OK, E2E Mock 100% verificado (`'S'`, `'P'`, transición `'P'->'N'`, revocación, re-login y `'N'`), conectividad BFF `Api` (`SystemKey` `CredId: 98` + `401` negativos + manejo seguro de `502` ante `ERR_INTERNAL_SERVER` en instancia local MicroID `:8021`), `CA-01` a `CA-11` certificados y `AdmUser` intacto. |
