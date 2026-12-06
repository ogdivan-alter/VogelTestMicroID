# Plan de Implementación: Asignación de Roles a Usuarios y Privilegios a Roles (`AdmUser` / `AdmRole`)

- **Requerimiento asociado:** [Requerimiento_AdmUserRolesPrivs.md](Requerimiento_AdmUserRolesPrivs.md)
- **Rama Git:** `adm-user-roles-privs`
- **Fecha de creación:** 2026-12-04

---

## Tablero de Seguimiento General

| Fase | Descripción | Estado | Responsable |
|---|---|---|---|
| **Fase 0** | Levantamiento, rama Git y documentación en `reqs/` | Completada | Analista de Requerimientos |
| **Fase 1** | Contratos compartidos en `Vogel.Shared` y soporte en `MockDataService` | Completada | Backend / Shared |
| **Fase 2** | BFF Backend (`Vogel.Server`): Interfaces, Controladores, Proveedores `Api` (MicroID) y `Mock` | Completada | Backend |
| **Fase 3** | Frontend Blazor (`Vogel.Client`): Estado, `AdmUserRolesModal` y botón `"Ver Roles"` en `AdmUserForm` | Completada | Frontend |
| **Fase 4** | Frontend Blazor (`Vogel.Client`): Estado, `AdmRolePrivilegesModal` (Árbol + Drag & Drop + Panel Granular) y botón `"Ver Privilegios"` en `AdmRoleForm` | Completada | Frontend |
| **Fase 5** | Pruebas automatizadas en `Vogel.Tests` (Backend `Api`/`Mock`, Controladores/RBAC y bUnit Frontend) | Completada | Desarrollo / QA |
| **Fase 6** | Auditoría de Seguridad de la Información (`vogel-infosec-guardian`) y remediación | Completada | `vogel-infosec-guardian` |
| **Fase 7** | Verificación QA End-to-End (`vogel-qa-verifier`) en modo `Mock` y `Api` | Completada | `vogel-qa-verifier` |
| **Fase 8** | Archivo en `VogelTestMicroID-Docs`, limpieza de `reqs/` y Pull Request hacia `main` | Pendiente | Gestor de Flujo |

---

## Detalle de Fases y Tareas

### Fase 0: Levantamiento y Documentación
- [x] **T0.1** Verificar estado de `main` (PR #19 mergeado) y crear rama `adm-user-roles-privs`.
- [x] **T0.2** Explorar contratos reales de MicroID (`UserController`, `RoleController`, `PrivilegeController`) en modo solo lectura.
- [x] **T0.3** Resolver definiciones funcionales y de seguridad con el usuario.
- [x] **T0.4** Generar `reqs/Requerimiento_AdmUserRolesPrivs.md` y `reqs/Plan_Implementacion_AdmUserRolesPrivs.md`.
- [x] **T0.5** Obtener aprobación explícita del usuario para iniciar la implementación.

---

### Fase 1: Contratos Compartidos (`Vogel.Shared`) y Datos Mock
- [x] **T1.1** Extender `Vogel.Shared/DTOs/UserAdminDtos.cs` con:
  - `UserRoleAssignmentItemDto`, `UserRolesResponseDto`, `SyncUserRolesRequestDto` (con `IValidatableObject` y `MaxRolesPerSync = 200`), `SyncUserRolesResponseDto`.
- [x] **T1.2** Extender `Vogel.Shared/DTOs/RoleAdminDtos.cs` con:
  - `PrivilegeAccessDto` (7 permisos booleanos), `RolePrivilegeNodeDto`, `RolePrivilegesTreeResponseDto`, `RolePrivilegeMutationItemDto`, `PrivilegeReparentItemDto`, `SyncRolePrivilegesRequestDto` (con `IValidatableObject` y `MaxPrivilegesPerSync = 200`), `SyncRolePrivilegesResponseDto`.
- [x] **T1.3** Extender `IMockDataService` y `MockDataService` para persistir en memoria:
  - Asignaciones `user_role` por sistema (consulta de roles activos asignados/disponibles y sincronización).
  - Asignaciones `role_privilege` con matriz `PrivilegeAccessDto` (consulta de todos los privilegios activos del sistema + estado de asociación y `Access`, sincronización de altas/actualizaciones/bajas).
  - Reasignación de `IdParent` de privilegios con validación estricta de existencia, estado activo, mismo `idSystem` y detección de ciclos.
- [x] **T1.4** Verificar compilación de `Vogel.Shared`.

---

### Fase 2: BFF Backend (`Vogel.Server`) — Desacoplado, `Api` (MicroID) y `Mock`
- [x] **T2.1** Extender `IUserAdminProviderService` con:
  - `ListAssignableRolesAsync(token, cancellationToken)`
  - `GetUserRolesAsync(token, idUser, cancellationToken)`
  - `SyncUserRolesAsync(token, idUser, request, cancellationToken)`
- [x] **T2.2** Extender `IRoleAdminProviderService` con:
  - `GetRolePrivilegesTreeAsync(token, idRole, cancellationToken, targetSystemId)`
  - `SyncRolePrivilegesAsync(token, idRole, request, cancellationToken, targetSystemId)`
- [x] **T2.3** Agregar modelos de transporte MicroID en `Vogel.Server/Models/MicroId/MicroIdUserModels.cs` y `MicroIdRoleModels.cs`:
  - Contratos para `/user/listrole`, `/user/oplistrole`, `/user/addrole`, `/user/removerole`.
  - Contratos para `/role/listpriv`, `/role/oplistpriv`, `/role/add`, `/role/updatepriv`, `/role/remove` y `PrivilegeAccess` JSONB.
- [x] **T2.4** Implementar los nuevos métodos en `MicroIdUserAdminService` y `MockUserAdminService`.
- [x] **T2.5** Implementar los nuevos métodos en `MicroIdRoleAdminService` y `MockRoleAdminService`:
  - Unificación de `listpriv` + `oplistpriv` en `RolePrivilegesTreeResponseDto`.
  - Validación de ciclos sobre el grafo resultante antes de aplicar `ReparentChanges`.
  - Orquestación segura en `SyncRolePrivilegesAsync`: `POST /priv/update` (reparent, `0` para raíz) → `POST /role/remove` → `POST /role/add` → `POST /role/updatepriv` → reconsulta consolidada.
- [x] **T2.6** Exponer endpoints en `UsersController`:
  - `GET /api/users/assignable-roles` (`IsSystemAdmin` + `Create` o `Modify` en `/admsec/user`).
  - `GET /api/users/{id:int}/roles` (`IsSystemAdmin` + `Modify` en `/admsec/user`).
  - `PUT /api/users/{id:int}/roles` (`AdminMutation`, `IsSystemAdmin` + `Modify`, permitiendo `Create` únicamente si `DisassociateRoleIds` está vacío).
- [x] **T2.7** Exponer endpoints en `RolesController`:
  - `GET /api/roles/{id:int}/privileges` (`AuthorizeAndResolveTargetSystemAsync` + `Modify` en `/admsec/role`).
  - `PUT /api/roles/{id:int}/privileges` (`AdminMutation`, `AuthorizeAndResolveTargetSystemAsync` + `Modify` en `/admsec/role` + verificación obligatoria de `Modify` en `/admsec/priv` cuando `ReparentChanges.Count > 0`).
- [x] **T2.8** Verificar compilación de `Vogel.Server`.

---

### Fase 3: Frontend Blazor (`Vogel.Client`) — `"Ver Roles"` en `AdmUser`
- [x] **T3.1** Extender `IAdmUserStateService` y `AdmUserStateService` con `GetAssignableRolesAsync()`, `GetUserRolesAsync(idUser)` y `SyncUserRolesAsync(idUser, request)`.
- [x] **T3.2** Crear `AdmUserRolesModal.razor`, `AdmUserRolesModal.razor.cs` y `AdmUserRolesModal.razor.css` (Code-Behind) siguiendo el patrón de `AdmUserSystemsModal`:
  - Modo edición (carga `GetUserRolesAsync`, persiste con `SyncUserRolesAsync` al pulsar `"Aceptar cambios"`).
  - Modo creación borrador (carga `GetAssignableRolesAsync`, confirma selección en memoria al pulsar `"Aceptar cambios"`).
  - Búsqueda local, transferencia `<` / `>`, resumen de cambios pendientes, cierre con `"Cancelar"` / `Esc`.
- [x] **T3.3** Integrar el botón `"Ver Roles"` (`#btnViewUserRoles`, `icons/roles.svg`) en `AdmUserForm.razor` y `AdmUserForm.razor.cs`:
  - Visible para `IsSystemAdmin` en todos los sistemas en edición (`CanModify && !IsDeactivated`) y creación (`CanCreate`), oculto en consulta (`Read`).
  - Mostrar contador de roles en borrador en creación (`Ver Roles (N)`).
  - Al guardar usuario nuevo y obtener `IdUser`, invocar `SyncUserRolesAsync` con los roles en borrador; si falla, informar con trazabilidad clara del `IdUser` creado.
- [x] **T3.4** Verificar compilación de `Vogel.Client`.

---

### Fase 4: Frontend Blazor (`Vogel.Client`) — `"Ver Privilegios"` en `AdmRole`
- [x] **T4.1** Extender `IAdmRoleStateService` y `AdmRoleStateService` con `GetRolePrivilegesAsync(idRole, idSystem)` y `SyncRolePrivilegesAsync(idRole, request, idSystem)`.
- [x] **T4.2** Crear componente de nodo recursivo `RolePrivilegeTreeNode.razor` + `RolePrivilegeTreeNode.razor.cs` y modal `AdmRolePrivilegesModal.razor` + `AdmRolePrivilegesModal.razor.cs` + `AdmRolePrivilegesModal.razor.css` (Code-Behind):
  - Construcción del árbol en memoria con todos los privilegios activos del sistema del rol, ubicando huérfanos en la raíz.
  - Checkbox independiente por nodo (sin cascada); al marcar un privilegio nuevo inicializa `Read = true` y los otros 6 en `false`.
  - Panel derecho con los 7 permisos granulares (`Read`, `Create`, `Modify`, `Delete`, `Validate`, `Execute`, `Approve`) habilitados cuando el nodo seleccionado está asociado.
  - Drag & Drop habilitado únicamente si el usuario tiene `Modify` sobre `/admsec/priv`, con zona de soltado a raíz (`id_parent = 0`), nota informativa de impacto global y bloqueo de ciclos (mismo nodo o descendientes).
  - Cálculo de delta (`AddPrivileges`, `UpdatePrivileges`, `RemovePrivilegeIds`, `ReparentChanges`), resumen de cambios pendientes, descarte con `"Cancelar"` / `Esc` y persistencia diferida al pulsar `"Aceptar cambios"`.
- [x] **T4.3** Integrar el botón `"Ver Privilegios"` (`#btnViewRolePrivileges`, `icons/privileges.svg`) en `AdmRoleForm.razor` y `AdmRoleForm.razor.cs`, visible únicamente en edición de rol activo con permiso `Modify` sobre `/admsec/role`.
- [x] **T4.4** Verificar compilación completa de la solución (`dotnet build`).

---

### Fase 5: Pruebas Automatizadas (`Vogel.Tests`)
- [x] **T5.1** Pruebas unitarias de `UsersController` (RBAC fail-closed: 401/403 para `Read`, 200 para `Modify`/`Create`, validación de payload y delegación agnóstica).
- [x] **T5.2** Pruebas unitarias de `RolesController` (RBAC fail-closed: 403 para `Read`, 403 si `ReparentChanges` no vacío sin `Modify` en `/admsec/priv`, aislamiento multi-sistema, validación de payload).
- [x] **T5.3** Pruebas de proveedores `MicroIdUserAdminService`, `MockUserAdminService`, `MicroIdRoleAdminService` y `MockRoleAdminService` (incluyendo detección de ciclos en `ReparentChanges`, huérfanos, orquestación de `/priv/update`, `/role/remove`, `/role/add`, `/role/updatepriv`).
- [x] **T5.4** Pruebas bUnit de `AdmUserForm` / `AdmUserRolesModal` (visibilidad del botón en edición/creación vs `Read` en sistemas no-MICROID y MICROID, flujo de creación con roles en borrador y fallo parcial) y `AdmRoleForm` / `AdmRolePrivilegesModal` (árbol con huérfanos en raíz, sin cascada, `Read = true` por defecto, panel de 7 permisos, Drag & Drop habilitado/oculto según `Modify` en `/admsec/priv`, prevención de ciclos, guardado diferido).
- [x] **T5.5** Ejecutar `dotnet test` y confirmar 100% de pruebas en verde.

---

### Fase 6: Auditoría InfoSec (`vogel-infosec-guardian`)
- [x] **T6.1** Ejecutar auditoría de `vogel-infosec-guardian` sobre los cambios de la rama `adm-user-roles-privs` (RBAC fail-closed, escalada en `ReparentChanges`, restricción DOM, rate limiting, sanitización de errores/logs, cero URLs hardcodeadas).
- [x] **T6.2** Remediar cualquier hallazgo y revalidar hasta obtener dictamen **APROBADO**.

---

### Fase 7: Certificación QA End-to-End (`vogel-qa-verifier`)
- [x] **T7.1** Ejecutar verificación QA End-to-End en modo `Mock` y modo `Api` (si MicroID está disponible) cubriendo `CA-01` a `CA-11`.
- [x] **T7.2** Corregir cualquier incidencia detectada y confirmar dictamen **APROBADO**.

---

### Fase 8: Cierre, Archivo Documental y Pull Request
- [ ] **T8.1** Archivar los 2 documentos finales y `Cierre_RFC.md` en `VogelTestMicroID-Docs/rfc/rfc_YYYYMMDD_adm_user_roles_privs/`, actualizar `README.md` y hacer `commit` + `push` en el repo de documentación.
- [ ] **T8.2** Eliminar los 2 documentos temporales de `reqs/` en la rama `adm-user-roles-privs`.
- [ ] **T8.3** Hacer `push` de la rama `adm-user-roles-privs` y abrir el Pull Request hacia `main`.

---

## Registro de Seguimiento

| Fecha | Fase | Nota |
|---|---|---|
| 2026-12-04 | Fase 0 | Rama `adm-user-roles-privs` creada desde `main` (`07ad56a`). Contratos MicroID verificados en solo lectura y definiciones acordadas con el usuario. Documentos generados en `reqs/` pendientes de aprobación. |
| 2026-12-05 | Fase 0 | Aprobación explícita del usuario recibida. Commit inicial de `reqs/` realizado. |
| 2026-12-05 | Fase 1 | Completada (`Vogel.Shared`): DTOs para roles de usuario y privilegios de rol (`PrivilegeAccessDto`, `IValidatableObject`, `Max*=200`) y soporte thread-safe en `MockDataService`. Build 0 errores, 315/315 tests OK. |
| 2026-12-05 | Fase 2 | Completada (`Vogel.Server`): proveedores `MicroId*` y `Mock*` para roles de usuario y árbol/permisos/reparent de privilegios de rol, endpoints RBAC en `UsersController` y `RolesController`, stubs de pruebas actualizados. Build 0 errores, 315/315 tests OK. |
| 2026-12-05 | Fase 3 | Completada (`Vogel.Client` — `AdmUser`): `AdmUserStateService`, `AdmUserRolesModal` (edición + borrador en creación) y botón `"Ver Roles"` en `AdmUserForm` con persistencia post-creación. Build 0 errores, 315/315 tests OK. |
| 2026-12-05 | Fase 4 | Completada (`Vogel.Client` — `AdmRole`): `AdmRoleStateService`, `RolePrivilegeTreeNode`, `AdmRolePrivilegesModal` (árbol con huérfanos en raíz, 7 permisos granulares, Drag & Drop condicional con prevención de ciclos y guardado diferido) y botón `"Ver Privilegios"` en `AdmRoleForm`. Build 0 errores, 315/315 tests OK. |
| 2026-12-05 | Fase 5 | Completada (`Vogel.Tests`): +22 pruebas nuevas (`AdmUserRolesControllerAndProviderTests`, `AdmRolePrivilegesControllerAndProviderTests`, `AdmUserRolesAndRolePrivilegesClientTests`). Build 0 errores/0 warnings, 337/337 tests OK. |
| 2026-12-05 | Fase 6 | Completada (InfoSec **APROBADO**): 0 hallazgos (0 Críticos/Altos/Medios/Bajos). Validados RBAC fail-closed, escalada en `ReparentChanges`, anti-BOLA/IDOR, prevención de ciclos, restricción DOM y sanitización de logs. |
| 2026-12-05 | Fase 7 | Completada (QA E2E **APROBADO**): build 0 errores/0 warnings, **337/337** tests OK, E2E Mock 100% verificado (roles de usuario, árbol con huérfano `300`, permisos granulares, reparenting y ciclo `422`), endpoints fail-closed `401` en `Api` (instancia externa MicroID `:8021` con timeout) y `CA-01` a `CA-11` certificados. |
| 2026-12-05 | Ajuste UI | Ajustes solicitados previo al PR: árbol de privilegios muestra solo `Title` (sin `Codename`), filtro restringido a título o código, y permisos granulares únicamente en español (sin sufijo inglés). Build 0 errores, **337/337** tests OK. |
| 2026-12-05 | Fase 1 | Contratos compartidos en `Vogel.Shared` (`UserAdminDtos.cs`, `RoleAdminDtos.cs`) y soporte completo thread-safe en `IMockDataService` / `MockDataService` implementados. `dotnet build` (0 errores, 0 advertencias) y `dotnet test` (315/315 en verde). |
