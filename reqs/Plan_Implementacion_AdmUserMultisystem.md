# Plan de Implementación: Administración de Usuarios Multi-Sistema (`AdmUser`)

- **Requerimiento asociado:** [`Requerimiento_AdmUserMultisystem.md`](./Requerimiento_AdmUserMultisystem.md)
- **Rama de trabajo:** `adm-user-multisystem-ux`
- **Fecha de creación:** 2026-12-04

---

## 1. Tablero de Seguimiento General

| Fase | Descripción | Estado | Responsable / Agente |
|---|---|---|---|
| **Fase 0** | Levantamiento, rama y documentación en `reqs/` (aprobación del usuario) | ✅ Completada | `@vogel-req-analyst` |
| **Fase 1** | Contratos compartidos (`Vogel.Shared`) y modelos internos MicroID (`Vogel.Server`) | ✅ Completada | Desarrollo |
| **Fase 2** | Proveedores BFF (`IUserAdminProviderService`, `MicroIdUserAdminService`, `MockUserAdminService`) | ✅ Completada | Desarrollo |
| **Fase 3** | Controlador BFF (`UsersController`) con RBAC, rate-limiting y doble barrera `MICROID` | ✅ Completada | Desarrollo |
| **Fase 4** | Estado Frontend (`IAdmUserStateService`, `AdmUserStateService`) e íconos SVG (`chevron-left`, `chevron-right`) | ✅ Completada | Desarrollo |
| **Fase 5** | Vistas Frontend (`AdmUserFilter`, `AdmUserForm` predictivo + desasociación, `AdmUserSystemsModal`) y estilos CSS | ✅ Completada | Desarrollo |
| **Fase 6** | Pruebas unitarias y de integración (`Vogel.Tests`) | ✅ Completada | Desarrollo |
| **Fase 7** | Auditoría de Seguridad de la Información (InfoSec) | ✅ Completada | `@vogel-infosec-guardian` |
| **Fase 8** | Verificación QA End-to-End (Desktop + Mobile, Mock/Api) | ✅ Completada | `@vogel-qa-verifier` |
| **Fase 8B** | **Ampliación `MICROID` (`CA-09`, `CA-10`):** `"Ver Sistemas"` habilitado en Creación sin asociación por defecto a `MICROID` + listado global de usuarios en `MICROID` (Shared, Backend, Frontend, Tests, Delta InfoSec + QA) | ✅ Completada | Desarrollo + InfoSec + QA |
| **Pausa** | **Revisión y aprobación explícita del usuario antes del cierre** | 🟡 En revisión | Usuario |
| **Fase 9** | Archivo en `VogelTestMicroID-Docs`, limpieza de `reqs/` y apertura de Pull Request hacia `main` | ⬜ Pendiente | `@vogel-req-analyst` |

---

## 2. Fases y Tareas Verificables

### Fase 1: Contratos Compartidos (`Vogel.Shared`) y Modelos MicroID (`Vogel.Server`)
- [x] **T1.1** Agregar DTOs en `Vogel.Shared/DTOs/UserAdminDtos.cs`:
  - `UserSearchItemDto` / `UserSearchResponseDto` (respuesta de búsqueda predictiva, máx. 5 coincidencias con `IdUser`, `Username`, `FirstName`, `LastName`, `Email`, `Alias`, `Sysauth`, `Mfa`, `Avatar`, `Status`).
  - `EnrollExistingUserRequestDto` y `EnrollExistingUserResponseDto` (campos editables + `ConfirmReactivate`).
  - `UserSystemAssignmentItemDto`, `UserSystemsResponseDto` (`Associated`, `Available`), `SyncUserSystemsRequestDto` (`AssociateSystemIds`, `DisassociateSystemIds`) y `SyncUserSystemsResponseDto`.
- [x] **T1.2** Actualizar/agregar modelos MicroID en `Vogel.Server/Models/MicroId/MicroIdUserModels.cs` y `MicroIdUserSystemModels.cs`:
  - Permitir `int? IdSystem` en `MicroIdListUserRequest` para invocar `POST /user/list` con `id_system: null`.
  - Agregar modelos de request/response para `POST /sysusr/delete`, `POST /sysusr/listsys` y `POST /sysusr/oplistsys` si no existen aún.

### Fase 2: Proveedores BFF (`IUserAdminProviderService`, `Api` y `Mock`)
- [x] **T2.1** Extender `Vogel.Server/Services/IUserAdminProviderService.cs` con:
  - `SearchGlobalUsersAsync(string token, string term, CancellationToken cancellationToken)`
  - `EnrollExistingUserAsync(string token, int idUser, EnrollExistingUserRequestDto request, CancellationToken cancellationToken)`
  - `GetUserSystemsAsync(string token, int idUser, CancellationToken cancellationToken)`
  - `SyncUserSystemsAsync(string token, int idUser, SyncUserSystemsRequestDto request, CancellationToken cancellationToken)`
- [x] **T2.2** Actualizar `MicroIdUserAdminService.cs`:
  - Remover `DeactivatedSystemUsersCache` obsoleto y fijar las operaciones base al sistema configurado (`_options.SystemNumericId`).
  - Implementar `SearchGlobalUsersAsync` consumiendo `POST /user/list` con `id_system: null`, `status: null`, `search: term`, ordenando coincidencias de `username` y limitando a máximo 5 resultados.
  - Implementar `EnrollExistingUserAsync`: si usuario está inactivo exigir `ConfirmReactivate == true` y ejecutar `POST /user/reactivate` → `POST /user/update` → `POST /sysusr/create`; si está activo ejecutar `POST /user/update` → `POST /sysusr/create`.
  - Cambiar `DeactivateUserAsync` para invocar únicamente `POST /sysusr/delete` (`id_system`, `id_user`, `del_description`) conservando ownership check y bloqueo de auto-desasociación (`422`).
  - Implementar `GetUserSystemsAsync` (`POST /sysusr/listsys` + `POST /sysusr/oplistsys`) y `SyncUserSystemsAsync` (`POST /sysusr/create` / `POST /sysusr/delete` con validación anti-auto-desasociación de `MICROID`).
- [x] **T2.3** Actualizar `MockUserAdminService.cs`:
  - Implementar todos los nuevos métodos en memoria (thread-safe), incluyendo datos semilla con usuarios activos en otros sistemas y al menos un usuario inactivo (`Status = "I"`) para pruebas locales.
  - Actualizar `DeactivateUserAsync` en Mock para remover solo el vínculo en `_userSystemLinks` sin cambiar `Status` global del usuario.

### Fase 3: Controlador BFF (`UsersController`)
- [x] **T3.1** Actualizar endpoints existentes en `Vogel.Server/Controllers/UsersController.cs`:
  - Retirar la dependencia de `idSystem` arbitrario en `List`, `GetById`, `Create`, `Update`, `Deactivate` y `Reactivate` (siempre se resuelve al sistema de sesión configurado).
- [x] **T3.2** Agregar nuevos endpoints en `UsersController.cs`:
  - `GET /api/users/search?term=...` (RBAC `Create`, validación de longitud de `term`, rate limiting).
  - `POST /api/users/{id:int}/enroll` (RBAC `Create`, `[EnableRateLimiting("AdminMutation")]`, validación completa de payload).
  - `GET /api/users/{id:int}/systems` (RBAC `Read` + doble barrera *fail-closed* `SystemId == "MICROID"` y `IsMicroIdSystemAdmin`).
  - `PUT /api/users/{id:int}/systems` (RBAC `Modify` + doble barrera *fail-closed* `SystemId == "MICROID"` y `IsMicroIdSystemAdmin` + `[EnableRateLimiting("AdminMutation")]`).

### Fase 4: Estado Frontend e Íconos SVG (`Vogel.Client`)
- [x] **T4.1** Agregar íconos SVG estáticos en `Vogel.Client/wwwroot/icons/`:
  - `chevron-left.svg` (para botón `"Asociar (<)"`)
  - `chevron-right.svg` (para botón `"Desasociar (>)"`)
- [x] **T4.2** Actualizar `IAdmUserStateService.cs` y `AdmUserStateService.cs`:
  - Retirar el estado y métodos de selección de sistema (`AvailableSystems`, `SelectedSystemId`, `SetSelectedSystemAsync`, `LoadAvailableSystemsAsync`) de `AdmUser`.
  - Agregar métodos tipados: `SearchGlobalUsersAsync(string term)`, `EnrollExistingUserAsync(int idUser, EnrollExistingUserRequestDto request)`, `GetUserSystemsAsync(int idUser)` y `SyncUserSystemsAsync(int idUser, SyncUserSystemsRequestDto request)`.

### Fase 5: Vistas Blazor Code-Behind y Estilos (`Vogel.Client`)
- [x] **T5.1** Actualizar `AdmUserFilter.razor` y `AdmUserFilter.razor.cs`:
  - Remover el `<select>` de sistema (`#adm-user-filter-system`) manteniendo los filtros de Estado, Autenticación y Búsqueda.
- [x] **T5.2** Actualizar `AdmUserForm.razor` y `AdmUserForm.razor.cs`:
  - Remover el campo/selector de sistema (`#selUserSystem` / `#txtUserSystem`).
  - Implementar autocompletado predictivo en `#txtUsername` (debounce, máx. 5 resultados, fuente en rojo para inactivos, selección de usuario existente pasando el formulario a modo edición/matrícula).
  - Implementar advertencia de confirmación en pantalla al guardar un usuario previamente inactivo: `"Este usuario estaba desactivado previamente, por favor confirmar que desea activarlo"`.
  - Actualizar sección 3 (desasociación del sistema actual) con textos precisos.
  - Ubicar el botón `"Ver Sistemas"` en `.vogel-form-actions` alineado a la izquierda, renderizado estrictamente bajo `@if (CanShowViewSystemsButton)` (`SessionState.IsMicroIdSystemAdmin && IdUser > 0`).
- [x] **T5.3** Crear el diálogo flotante `AdmUserSystemsModal.razor` + `AdmUserSystemsModal.razor.cs`:
  - Panel izquierdo `<h3>Sistemas Asociados</h3>` + filtro de texto + lista multiselección con checkbox a la izquierda.
  - Franja central con 2 botones solo-ícono SVG (`chevron-left.svg` / `chevron-right.svg`) y tooltips `"Asociar (<)"` / `"Desasociar (>)"`.
  - Panel derecho `<h3>Sistemas Disponibles</h3>` + filtro de texto + lista multiselección con checkbox a la izquierda.
  - Guardado diferido únicamente al hacer clic en **`"Aceptar cambios"`**; soporte de modo solo lectura cuando el operador tiene `Read` sin `Modify`.
- [x] **T5.4** Agregar estilos CSS en `Vogel.Client/wwwroot/css/` (dropdown predictivo con clase roja para inactivos, barra de acciones izquierda/derecha, modal flotante de 2 paneles responsivo Desktop/Mobile).

### Fase 6: Pruebas Unitarias y de Integración (`Vogel.Tests`)
- [x] **T6.1** Agregar pruebas en `Vogel.Tests/` cubriendo:
  - `MicroIdUserAdminService`: `SearchGlobalUsersAsync` (`id_system = null`, máx. 5, activos + inactivos), `EnrollExistingUserAsync` (activo vs inactivo con y sin `ConfirmReactivate`), `DeactivateUserAsync` (solo `POST /sysusr/delete`, bloqueo auto-desasociación), `GetUserSystemsAsync` y `SyncUserSystemsAsync`.
  - `MockUserAdminService`: paridad completa de búsqueda global, matrícula/reactivación, desasociación y sincronización de sistemas.
  - `UsersController`: autorización RBAC granular y doble barrera `403 Forbidden` en `/api/users/{id}/systems` cuando `SystemId != "MICROID"` o usuario no es `IsMicroIdSystemAdmin`.
- [x] **T6.2** Ejecutar `dotnet build` y `dotnet test` con 0 errores y 100% de pruebas en verde.

### Fase 7: Auditoría InfoSec (`@vogel-infosec-guardian`)
- [x] **T7.1** Invocar `@vogel-infosec-guardian` sobre los cambios de la rama `adm-user-multisystem-ux` (OWASP A01, anti-BOLA, CWE-209, exclusión estricta DOM, anti-self-lockout, cero URLs/secretos).
- [x] **T7.2** Resolver cualquier hallazgo Bloqueante/Alto/Medio y obtener dictamen **APROBADO**.

### Fase 8: Verificación QA End-to-End (`@vogel-qa-verifier`)
- [x] **T8.1** Invocar `@vogel-qa-verifier` para validar todos los Criterios de Aceptación (`CA-01` a `CA-08`) en Desktop y Mobile (autocompletado con inactivo en rojo, confirmación de reactivación, desasociación sin inactivar globalmente, diálogo `"Ver Sistemas"` en `MICROID`, verificación negativa fuera de `MICROID`).
- [x] **T8.2** Corregir cualquier incidencia visual o funcional reportada hasta obtener veredicto **APROBADO**.

### Fase 8B: Ampliación Exclusiva `MICROID` (`CA-09` y `CA-10`)
- [x] **T8B.1 (`Vogel.Shared`):** Agregar `List<int>? SystemIds` opcional a `CreateUserRequestDto` (validando IDs `> 0` y límite máximo `100` elementos sin duplicados).
- [x] **T8B.2 (`Vogel.Server` — `MicroIdUserAdminService` y `MockUserAdminService`):**
  - **Listado global en `MICROID` (`CA-10`):** Cuando el sistema configurado es `MICROID`, `ListUsersAsync` consulta todos los usuarios globales (`POST /user/list` con `id_system: null` en `Api`; todos los usuarios en `Mock`), y `GetUserAsync` / `UpdateUserAsync` / `ReactivateUserAsync` permiten operar sobre cualquier usuario global (en sistemas satélite se mantiene el ownership estricto sobre `_options.SystemNumericId`).
  - **Creación sin asociación por defecto a `MICROID` (`CA-09`):** Cuando el sistema configurado es `MICROID`, `CreateUserAsync` crea el usuario (`POST /user/create`) y solo invoca `POST /sysusr/create` para los IDs explícitamente enviados en `request.SystemIds` (si viene nulo o vacío, no asocia a `MICROID`). En sistemas satélite, ignora `request.SystemIds` y asocia automáticamente al sistema configurado.
- [x] **T8B.3 (`Vogel.Client` — `AdmUserForm` y `AdmUserSystemsModal`):**
  - Habilitar el botón `"Ver Sistemas"` también en modo Creación (`IdUser == 0`) cuando `SessionState.IsMicroIdSystemAdmin && SystemCode == "MICROID"` (mostrando contador si hay sistemas preseleccionados, p. ej. `"Ver Sistemas (N)"`).
  - Soportar modo creación en `AdmUserSystemsModal`: cargar sistemas activos desde `GET /api/systems?status=A` (panel izquierdo inicia vacío o con preseleccionados, panel derecho con los restantes activos) y devolver los IDs elegidos al padre al pulsar `"Aceptar cambios"` sin llamar aún al backend.
  - Enviar `SystemIds` en `CreateUserRequestDto` al pulsar Guardar en `AdmUserForm`.
- [x] **T8B.4 (Pruebas Unitarias + Delta InfoSec + QA E2E):**
  - Ampliar `Vogel.Tests/AdmUserMultisystemTests.cs` cubriendo listado global en `MICROID` vs aislado en satélite, creación en `MICROID` con `SystemIds` vacío (sin asociar a `MICROID`) y con `SystemIds = [2, 3]`, y bloqueo/ignorado de `SystemIds` en satélite.
  - Verificar `dotnet build` (`0` errores, `0` advertencias), `dotnet test` (`100%` en verde), revisión delta InfoSec y QA E2E (`CA-09` y `CA-10`).

### Pausa Obligatoria de Revisión del Usuario
- [ ] **P1** Presentar al usuario el resumen completo de implementación, resultados de pruebas, dictamen InfoSec y evidencia QA, y **esperar aprobación explícita** antes de ejecutar la Fase 9.

### Fase 9: Archivo en `VogelTestMicroID-Docs`, Limpieza y Pull Request
- [ ] **T9.1** Archivar los 2 documentos finales y generar `Cierre_RFC.md` en `VogelTestMicroID-Docs/rfc/rfc_YYYYMMDD_adm_user_multisystem_ux/`, actualizar su `README.md`, commitear y hacer `push`.
- [ ] **T9.2** Eliminar los 2 archivos temporales de `reqs/` en la rama `adm-user-multisystem-ux`, hacer `push` y abrir el Pull Request hacia `main`.

---

## 3. Registro de Seguimiento

| Fecha | Fase / Tarea | Evento / Decisión |
|---|---|---|
| 2026-12-04 | Fase 0 | Verificación en solo lectura de `F:\LABORATORIO\2026\MICROID`: confirmados `/sysusr/create`, `/sysusr/delete`, `/sysusr/listsys`, `/sysusr/oplistsys`, `/user/reactivate`, `/user/update`; detectado que `/user/list` requiere ajuste `id_system = null` para búsqueda global de activos/inactivos. |
| 2026-12-04 | Fase 0 | Usuario confirmó: (1) usar `id_system = null` en `POST /user/list` para autocompletado predictivo; (2) Opción A — mantener filtro `Estado` y botón `Reactivar` en `AdmUserFilter`/`AdmUserList`. |
| 2026-12-04 | Fase 0 | Rama `adm-user-multisystem-ux` creada desde `main` actualizada y documentos generados en `reqs/` para revisión del usuario. |
| 2026-12-04 | Fase 2 | Completadas `T2.1`, `T2.2` y `T2.3`: extendido `IUserAdminProviderService` e implementados `SearchGlobalUsersAsync`, `EnrollExistingUserAsync`, `GetUserSystemsAsync`, `SyncUserSystemsAsync` y desasociación segura en `MicroIdUserAdminService` (`POST /sysusr/delete`) y `MockUserAdminService`. Build limpio (0 advertencias, 0 errores) y 252/252 pruebas en verde. |
| 2026-12-04 | Fase 3 | Completadas `T3.1` y `T3.2`: agregado `AuthorizeMicroIdSystemManagementSessionAsync` en `ISystemAdminAuthorizationService` (`MicroId` y `Mock`), retirado `idSystem` arbitrario de `UsersController` y agregados `GET /search`, `POST /{id}/enroll`, `GET /{id}/systems` y `PUT /{id}/systems` con RBAC granular, rate limiting y doble barrera fail-closed `MICROID`. Build limpio (0 advertencias, 0 errores) y 252/252 pruebas en verde. |
| 2026-12-04 | Fase 4 | Completadas `T4.1` y `T4.2`: creados `chevron-left.svg` y `chevron-right.svg` (y verificado `systems.svg` existente); retirado estado/selector de sistema (`AvailableSystems`, `SelectedSystemId`, `IsLoadingSystems`, `LoadAvailableSystemsAsync`, `SetSelectedSystemAsync`, `?idSystem=`) de `IAdmUserStateService`, `AdmUserStateService`, `AdmUser`, `AdmUserFilter` y `AdmUserForm`; agregados métodos tipados `SearchGlobalUsersAsync`, `EnrollExistingUserAsync`, `GetUserSystemsAsync` y `SyncUserSystemsAsync`. Build limpio (0 advertencias, 0 errores) y 252/252 pruebas en verde. |
| 2026-12-04 | Fase 5 | Completadas `T5.1` a `T5.4`: verificado `AdmUserFilter` sin selector de sistema; implementado autocompletado predictivo en `AdmUserForm` (debounce 250ms, máx. 5, fuente roja en inactivos, confirmación exacta de reactivación, textos de desasociación y botón `"Ver Sistemas"` alineado a la izquierda bajo `@if (CanShowViewSystemsButton)`); creado `AdmUserSystemsModal` Code-Behind con 2 paneles, filtros locales, botones solo-ícono SVG `<` y `>`, modo solo lectura y guardado diferido en `"Aceptar cambios"`; agregados estilos responsivos en `app.css`. Build limpio (0 advertencias, 0 errores) y 252/252 pruebas en verde. |
