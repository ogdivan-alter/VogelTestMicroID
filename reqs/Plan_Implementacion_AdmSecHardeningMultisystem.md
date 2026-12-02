# Plan de Implementación: Endurecimiento Admin RBAC, Selector Multi-Sistema y Limpieza UI (Issues #11, #12 y #13)

**Fecha:** 2026-11-29  
**Rama:** `adm-sec-hardening-multisystem`  
**Issues vinculados:** `#11`, `#12`, `#13`  
**Documento de Requerimiento:** [Requerimiento_AdmSecHardeningMultisystem.md](./Requerimiento_AdmSecHardeningMultisystem.md)  
**Estado:** Aprobado — En implementación (Fase 6 completada)

---

## 1. Tablero de Seguimiento General

| Fase | Descripción | Estado | Responsable |
|---|---|---|---|
| **Fase 1** | Contratos compartidos (`Vogel.Shared`): `User.IsSystemAdmin`, `IdSystem` en DTOs, limpieza de mensajes y datos `Mock` (`#11`, `#12`, `#13`) | `[x]` Completada | Dev Full-Stack |
| **Fase 2** | Autorización Admin de Sistema en BFF Auth y filtrado de `/admsec/priv`, `/admsec/role`, `/admsec/user` (`#13`) | `[x]` Completada | Dev Backend |
| **Fase 3** | Soporte multi-sistema seguro (anti-BOLA) en controladores y proveedores `Api`/`Mock` de `Privileges`, `Roles` y `Users` (`#12`, `#13`) | `[x]` Completada | Dev Backend |
| **Fase 4** | Frontend Blazor: guards `IsSystemAdmin` en `SessionState`/Menús/Vistas y selector de Sistema para Admin MicroID en `AdmPriv`, `AdmRole` y `AdmUser` (`#12`, `#13`) | `[x]` Completada | Dev Frontend |
| **Fase 5** | Limpieza integral de nombres técnicos de campos y valores en toda la UI `AdmSecurity` y mensajes visibles (`#11`) | `[x]` Completada | Dev Full-Stack |
| **Fase 6** | Actualización y ampliación de pruebas unitarias en `Vogel.Tests` y compilación limpia (`#11`, `#12`, `#13`) | `[x]` Completada | Dev Full-Stack |
| **Fase 7** | Auditoría de Seguridad de la Información (`vogel-infosec-guardian`) | `[ ]` Pendiente | `vogel-infosec-guardian` |
| **Fase 8** | Verificación QA End-to-End en modos `Mock` y `Api` (`vogel-qa-verifier`) | `[ ]` Pendiente | `vogel-qa-verifier` |
| **Fase 9** | Cierre documental en `VogelTestMicroID-Docs`, limpieza de `reqs/` y Pull Request a `main` cerrando `#11`, `#12` y `#13` | `[ ]` Pendiente | `vogel-req-analyst` |

---

## 2. Desglose de Fases y Tareas Verificables

### Fase 1 — Contratos Compartidos (`Vogel.Shared`) y Datos `Mock`
- `[x]` **T1.1** Agregar `public bool IsSystemAdmin { get; set; }` en `Vogel.Shared/Models/User.cs` (por defecto `false`).
- `[x]` **T1.2** Agregar `public int? IdSystem { get; set; }` en `CreatePrivilegeRequestDto`, `CreateRoleRequestDto` y `CreateUserRequestDto`, y limpiar textos técnicos de mensajes de validación en `PrivilegeAdminDtos.cs`, `RoleAdminDtos.cs`, `SystemAdminDtos.cs` y `UserAdminDtos.cs` (`#11`).
- `[x]` **T1.3** Extender `IMockDataService` y `MockDataService` con `HasActiveSystemAdminRoleAsync(string? username, int idSystem)` y actualizar perfiles de prueba en `Mock` (incluyendo un perfil con privilegios en `priv`/`role`/`user` pero sin rol administrador, y soporte multi-sistema en semillas de sistemas/roles/privilegios/usuarios).

### Fase 2 — Autorización Admin de Sistema y Filtrado en BFF Auth (`#13`)
- `[x]` **T2.1** Extender `ISystemAdminAuthorizationService` con `IsConfiguredSystemAdminAsync` y `AuthorizeConfiguredSystemAdminAsync`.
- `[x]` **T2.2** Implementar en `MicroIdSystemAdminAuthorizationService` la verificación en tiempo real vía `POST /auth` + `POST /user/get` + `POST /user/listrole` contra `_options.SystemNumericId` (`status = "A"`, `is_admin = true`), y en `MockSystemAdminAuthorizationService` contra `HasActiveSystemAdminRoleAsync`.
- `[x]` **T2.3** Actualizar `MicroIdAuthService` y `MockAuthProviderService` para poblar `User.IsSystemAdmin` y excluir `/admsec/priv`, `/admsec/role` y `/admsec/user` (y subrutas) en `LoginAsync` y `GetPrivilegesAsync` cuando `!isSystemAdmin`.

### Fase 3 — Controladores y Proveedores Multi-Sistema con Barrera Admin (`#12`, `#13`)
- `[x]` **T3.1** Extender `IPrivilegeAdminProviderService`, `IRoleAdminProviderService` e `IUserAdminProviderService` (y sus implementaciones `Api` y `Mock`) para aceptar `int? targetSystemId = null`, operando y validando pertenencia anti-BOLA contra `effectiveSystemId = targetSystemId ?? configuredSystemId`.
- `[x]` **T3.2** Actualizar `PrivilegesController`, `RolesController` y `UsersController` para:
  - Exigir `AuthorizeConfiguredSystemAdminAsync(token, ct)` (`403`) antes de evaluar RBAC (`#13`).
  - Aceptar `int? idSystem = null` en sus endpoints, autorizándolo únicamente cuando `IsMicroIdSystemAdminAsync == true` y rechazando con `403 Forbidden` si un usuario no-admin de MicroID intenta especificar un `idSystem` diferente al sistema configurado (`#12`).
  - Limpiar mensajes de error expuestos por controladores y servicios de nombres técnicos de campos (`#11`).

### Fase 4 — Frontend Blazor: Guards `IsSystemAdmin` y Selector Multi-Sistema (`#12`, `#13`)
- `[x]` **T4.1** Exponer `SessionState.IsSystemAdmin` y filtros defensivos para `/admsec/priv*`, `/admsec/role*` y `/admsec/user*` en `SessionState.cs`, `MainMenu.razor.cs` y `SecondaryMenu.razor.cs` (exclusión estricta en DOM con `@if`).
- `[x]` **T4.2** Reforzar guards de autenticación + `IsSystemAdmin` con redirección inmediata en `AdmPriv`, `AdmPrivForm`, `AdmRole`, `AdmRoleForm`, `AdmUser` y `AdmUserForm`.
- `[x]` **T4.3** Extender `IAdmPrivStateService`/`AdmPrivStateService`, `IAdmRoleStateService`/`AdmRoleStateService` e `IAdmUserStateService`/`AdmUserStateService` para gestionar el catálogo de sistemas activos (cargado solo si `SessionState.IsMicroIdSystemAdmin`), el `SelectedSystemId` y propagar `?idSystem=` al BFF.
- `[x]` **T4.4** Incorporar en `AdmPrivForm`, `AdmRoleForm` y `AdmUserForm` el selector de Sistema en el área donde actualmente se muestra el sistema (`@if (SessionState.IsMicroIdSystemAdmin && !IsEditMode)` renderiza `<select>`, en caso contrario renderiza el `<input readonly disabled>`), recargando privilegios padre al cambiar sistema en `AdmPrivForm`, y agregar el selector de Sistema en `AdmPrivFilter`, `AdmRoleFilter` y `AdmUserFilter` exclusivamente para `IsMicroIdSystemAdmin`.

### Fase 5 — Limpieza Integral de Nombres Técnicos y Valores en UI (`#11`)
- `[x]` **T5.1** Auditar y limpiar todas las etiquetas, encabezados de tabla, helpers, placeholders, tooltips, badges y validaciones en `AdmPriv*`, `AdmRole*`, `AdmSystem*` y `AdmUser*` para eliminar cualquier exposición de nombres internos de columnas o valores crudos (`is_admin = true`, `id_parent`, `ID_PARENT`, `del_description`, `codename`, `username`, `sysauth`, `allow_self_registration`, `self`, `NO`, etc.).
- `[x]` **T5.2** Ejecutar barrido automatizado sobre `Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/` verificando cero ocurrencias visibles al usuario de nombres técnicos de esquema.

### Fase 6 — Pruebas Unitarias (`Vogel.Tests`) y Compilación Limpia
- `[x]` **T6.1** Actualizar y ampliar pruebas en `AdminControllersTests.cs`, `PrivilegesControllerTests.cs`, `SystemAdminAuthorizationTests.cs`, `SystemRoleUserAdminServicesTests.cs` y `ClientAdminStateAndMenuGuardTests.cs` cubriendo:
  - Bloqueo `403` en `/api/privileges`, `/api/roles` y `/api/users` para usuarios sin rol admin (`#13`).
  - Exclusión de menú/privilegios para no-admins (`#13`).
  - Selección multi-sistema permitida para `IsMicroIdSystemAdmin` y bloqueada (`403` anti-BOLA) para no-admins de MicroID (`#12`).
  - Ausencia de mensajes técnicos en validaciones (`#11`).
- `[x]` **T6.2** Verificar `dotnet build Vogel.slnx` (`0` errores, `0` advertencias) y `dotnet test Vogel.slnx --no-build` (`100%` en verde).

### Fase 7 — Auditoría de Seguridad de la Información (`vogel-infosec-guardian`)
- `[x]` **T7.1** Auditar OWASP A01 en los dos niveles administrativos (`IsMicroIdSystemAdmin` vs `IsSystemAdmin`), anti-BOLA/IDOR sobre `idSystem`, exclusión estricta en DOM, CWE-209 (cero fuga de nombres de campos/esquema) y cabeceras HTTP.
- `[x]` **T7.2** Remediar cualquier hallazgo antes de avanzar a QA.

### Fase 8 — Verificación QA End-to-End (`vogel-qa-verifier`)
- `[x]` **T8.1** Verificar E2E en modo **`Mock`** todos los criterios `CA-01` a `CA-07` (admin MicroID multi-sistema, admin de sistema satélite, no-admin con privilegios asignados, textos limpios en UI).
- `[x]` **T8.2** Verificar E2E en modo **`Api`** contra MicroID real (`http://localhost:8021`) validando `admin_user` (acceso a los 4 módulos + creación multi-sistema en `role`/`privilege`/`user`) vs `carlos.gomez` (sin acceso en menú/DOM y `403` en los 4 controladores) y limpieza de datos temporales.

### Fase 9 — Cierre Documental y Pull Request (`vogel-req-analyst`)
- `[ ]` **T9.1** Archivar los 2 documentos finales y `Cierre_RFC.md` en `VogelTestMicroID-Docs/rfc/rfc_YYYYMMDD_adm_sec_hardening_multisystem/`, actualizar `README.md`, hacer `commit` y `push`.
- `[ ]` **T9.2** Eliminar los documentos temporales de `reqs/` en `adm-sec-hardening-multisystem`, subir la rama y abrir el Pull Request hacia `main` vinculando `Closes #11`, `Closes #12`, `Closes #13`.

---

## 3. Registro de Seguimiento

| Fecha | Evento | Detalle |
|---|---|---|
| 2026-11-29 | Creación de rama y documentación | PR #14 (`adm-system-role-user`) cerrado/mergeado en `main`. Creada nueva rama `adm-sec-hardening-multisystem` desde `main` actualizada. Analizados los issues `#11`, `#12` y `#13` junto con los contratos reales de MicroID (`role/create`, `privilege/create`, `user/listrole`) en modo solo lectura. Generados los documentos de requerimiento y plan de implementación en `reqs/` para revisión y aprobación del usuario. |
| 2026-11-29 | Fase 1 completada | Agregada propiedad `User.IsSystemAdmin` (`false` por defecto) en `Vogel.Shared/Models/User.cs`; agregado `IdSystem` opcional validado (`Range(1, int.MaxValue)`) en `CreatePrivilegeRequestDto`, `CreateRoleRequestDto` y `CreateUserRequestDto`; limpiados todos los mensajes técnicos de validación en `PrivilegeAdminDtos.cs`, `RoleAdminDtos.cs`, `SystemAdminDtos.cs` y `UserAdminDtos.cs` (`#11`); extendidos `IMockDataService` y `MockDataService` con `HasActiveSystemAdminRoleAsync(username, idSystem)`. |
| 2026-11-29 | Fase 2 completada | Extendido `ISystemAdminAuthorizationService` con `IsConfiguredSystemAdminAsync` y `AuthorizeConfiguredSystemAdminAsync` implementados en `MicroIdSystemAdminAuthorizationService` (vía `POST /auth` + `POST /user/get` + `POST /user/listrole` sobre `SystemNumericId`) y `MockSystemAdminAuthorizationService` (`HasActiveSystemAdminRoleAsync`). Actualizados `MicroIdAuthService` y `MockAuthProviderService` para poblar `User.IsSystemAdmin` y excluir `/admsec/priv`, `/admsec/role` y `/admsec/user` (y subrutas) cuando `!isSystemAdmin`. |
| 2026-11-29 | Fase 3 completada | Agregado `AuthorizeAndResolveTargetSystemAsync` en `ISystemAdminAuthorizationService` (`Api` y `Mock`) manteniendo los controladores 100% agnósticos al proveedor. Extendidos `IPrivilegeAdminProviderService`, `IRoleAdminProviderService`, `IUserAdminProviderService` y sus 6 implementaciones `Api`/`Mock` con `targetSystemId` opcional. Actualizados `PrivilegesController`, `RolesController` y `UsersController` con barrera administrativa obligatoria (`#13`), resolución anti-BOLA de `idSystem` solo para administradores de MicroID (`#12`) y limpieza de mensajes técnicos de validación en controladores y servicios (`#11`). |
| 2026-12-01 | Fase 4 completada | Expuesto `SessionState.IsSystemAdmin` y filtros defensivos en `MainMenu`/`SecondaryMenu` y `SessionState` para `/admsec/priv*`, `/admsec/role*` y `/admsec/user*`. Reforzados guards `IsSystemAdmin` con redirección inmediata en `AdmPriv*`, `AdmRole*` y `AdmUser*`. Extendidos `AdmPrivStateService`, `AdmRoleStateService` y `AdmUserStateService` con catálogo de sistemas activos (`GET /api/systems?status=A` solo para `IsMicroIdSystemAdmin`), `SelectedSystemId`, propagación `?idSystem=` y `GetActivePrivilegesForSystemAsync`. Integrado selector de Sistema en formularios de creación y filtros de los 3 módulos (solo para `IsMicroIdSystemAdmin`; `<input readonly disabled>` para el resto). Compilación limpia (`0` advertencias, `0` errores) y `244/244` pruebas en verde. |
| 2026-12-01 | Fase 5 completada | Limpiadas todas las etiquetas, encabezados de tabla, helpers, placeholders, tooltips, badges (`FormatAuthOption`, `FormatSysauth`, `FormatMfa`) y validaciones en `AdmPriv*`, `AdmRole*`, `AdmSystem*` y `AdmUser*` eliminando toda exposición de nombres de campos internos y valores crudos (`is_admin = true`, `id_parent`, `del_description`, `codename`, `username`, `sysauth`, `self`, `NO`, etc. — Issue `#11`). Barrido automatizado verificado con cero exposiciones visibles. |
| 2026-12-01 | Fase 6 completada | Limpiadas las 2 etiquetas restantes (`first_name`/`last_name`) en `AdmUserForm.razor` y ampliadas las pruebas unitarias en `SystemAdminAuthorizationTests`, `AdminControllersTests` y `PrivilegesControllerTests` cubriendo bloqueo `403` de no-admins (`#13`), resolución anti-BOLA multi-sistema (`#12`) y ausencia de nombres técnicos en mensajes de validación (`#11`). Compilación limpia (`0` advertencias, `0` errores) y `100%` de pruebas en verde. |
| 2026-12-01 | Fase 7 completada | Auditoría InfoSec (`vogel-infosec-guardian`) aprobada sin hallazgos Críticos ni Altos (OWASP A01, Anti-BOLA/IDOR, DOM estricto, desacoplamiento, cabeceras y `MICROID` intacto). Remediados los 6 hallazgos medios residuales de CWE-209 / `#11` (`H-01` a `H-06`) en `AdmPrivList.razor`, `AdmPrivForm.razor`, `AdmPrivFilter.razor`, `AdmRoleForm.razor`, `AdmSystemForm.razor` y `MicroIdRoleAdminService.cs`. Compilación limpia y pruebas en verde. |
| 2026-12-01 | Fase 8 completada | Verificación QA End-to-End (`vogel-qa-verifier`) aprobada al 100% (`88/88` aserciones HTTP E2E y `CA-01` a `CA-07` en `CUMPLE`): `T8.1` modo `Mock` (`64/64` tras corregir `BUG-QA-01` en `Program.cs` y `BUG-QA-01b` en `MockSystemAdminAuthorizationService.cs` para soporte real de sistema satélite) y `T8.2` modo `Api` contra MicroID real `http://localhost:8021` (`24/24` con `admin_user` y `carlos.gomez`). Compilación limpia (`0` advertencias, `0` errores), `247/247` pruebas unitarias en verde, puertos limpios y `MICROID` intacto. |
