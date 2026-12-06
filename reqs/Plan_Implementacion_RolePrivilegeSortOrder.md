# Plan de Implementación: Ordenamiento de Privilegios por `sort_order` en Edición de Roles

## Tablero General

| Fase | Descripción | Estado |
|---|---|---|
| Fase 1 | Contratos compartidos (`Vogel.Shared`) y `MockDataService` | `[x]` Completada |
| Fase 2 | Backend BFF (`Vogel.Server`: modelos MicroID, servicio y controlador) | `[x]` Completada |
| Fase 3 | Frontend Blazor Code-Behind (`Vogel.Client`: ícono, tree node y modal) | `[x]` Completada |
| Fase 4 | Pruebas Unitarias (`Vogel.Tests`) y compilación limpia | `[x]` Completada |
| Fase 5 | Auditoría InfoSec (`vogel-infosec-guardian`) | `[x]` Completada |
| Fase 6 | Verificación QA End-to-End contra MicroID y Mock (`vogel-qa-verifier`) | `[x]` Completada |

---

## Fase 1: Contratos Compartidos (`Vogel.Shared`) y `MockDataService`
- `[x]` **T1.1:** Agregar `SortOrder` a `PrivilegeAdminItemDto` y `RolePrivilegeNodeDto`.
- `[x]` **T1.2:** Agregar `PrivilegeSortOrderItemDto`, `SortOrderChanges` en `SyncRolePrivilegesRequestDto` (con validaciones `Range >= 0`, límite `MaxPrivilegesPerSync` y no duplicados en `Validate`) y `ReorderedCount` en `SyncRolePrivilegesResponseDto`.
- `[x]` **T1.3:** Actualizar `MockDataService` (`BuildRolePrivilegeNodesUnsafe` y `SyncRolePrivilegesAsync`) para ordenar por `SortOrder` y validar/aplicar `SortOrderChanges`.

## Fase 2: Backend BFF (`Vogel.Server`)
- `[x]` **T2.1:** Agregar `SortOrder` (`[JsonPropertyName("sort_order")]`) en `MicroIdPrivilegeDetailResponse`, `MicroIdCreatePrivilegeRequest`, `MicroIdUpdatePrivilegeRequest` y `MicroIdRolePrivilegeItemResponse`.
- `[x]` **T2.2:** Actualizar `MicroIdRoleAdminService` (`GetRolePrivilegesTreeAsync` y `SyncRolePrivilegesAsync`) para mapear/ordenar por `SortOrder` y persistir `SortOrderChanges` (consolidando `IdParent` + `SortOrder` por privilegio hacia `priv/update`).
- `[x]` **T2.3:** Actualizar `RolesController.SyncPrivileges` para exigir `PrivilegeAction.Modify` sobre `/admsec/priv` también cuando se envíe `SortOrderChanges`.

## Fase 3: Frontend Blazor Code-Behind (`Vogel.Client`)
- `[x]` **T3.1:** Crear `Vogel.Client/wwwroot/icons/chevron-up.svg` acorde al catálogo oficial de íconos.
- `[x]` **T3.2:** Agregar `InitialSortOrder` y `SortOrder` en `RolePrivilegeNodeViewModel`.
- `[x]` **T3.3:** Actualizar `RolePrivilegeTreeNode.razor` / `.razor.cs` con botones solo-ícono Subir/Bajar (bajo `@if (CanReparent)`), estado `disabled` en extremos y *drop slots* para reordenamiento por Drag & Drop.
- `[x]` **T3.4:** Actualizar `AdmRolePrivilegesModal.razor` / `.razor.cs` / `.razor.css` con ordenamiento por `SortOrder`, lógica de intercambio/reindexación secuencial (`TryMovePrivilege`, `TryReorderDrop`), resumen de cambios pendientes, visualización de `SortOrder` y envío de `SortOrderChanges`.

## Fase 4: Pruebas Unitarias (`Vogel.Tests`)
- `[x]` **T4.1:** Agregar pruebas en `AdmRolePrivilegesControllerAndProviderTests` para `SortOrder` en consulta, autorización `403` sin permiso en `/admsec/priv`, validación `sort_order < 0` y persistencia en `MicroIdRoleAdminService` y `MockDataService`.
- `[x]` **T4.2:** Agregar pruebas en `AdmUserRolesAndRolePrivilegesClientTests` para ordenamiento por `SortOrder`, mover arriba/abajo, reordenamiento por Drag & Drop, ausencia de botones en DOM cuando `!CanReparent` y envío de `SortOrderChanges`.
- `[x]` **T4.3:** Ejecutar `dotnet build Vogel.slnx` (0 errores, 0 advertencias) y `dotnet test Vogel.slnx --no-build` (100% superado).

## Fase 5: Auditoría InfoSec
- `[x]` **T5.1:** Invocar a `vogel-infosec-guardian` para auditar contratos, autorización fail-closed, prevención BOLA/IDOR, ausencia en DOM y ausencia de XSS.
- `[x]` **T5.2:** Aplicar remediaciones si existieran hallazgos.

## Fase 6: Verificación QA End-to-End
- `[x]` **T6.1:** Invocar a `vogel-qa-verifier` para validar compilación, pruebas unitarias y flujo real contra MicroID (`http://localhost:8021`) y modo `Mock`.
- `[x]` **T6.2:** Registrar resultados observados en el seguimiento del plan.

---

## Registro de Seguimiento
- *2026-12-06:* Creación de rama `role-privilege-sort-order` y generación de documentos de requerimiento y plan para aprobación.
- *2026-12-06:* Fase 1 completada (`Vogel.Shared`: `PrivilegeAdminDtos`, `RoleAdminDtos`, `MockDataService`).
- *2026-12-06:* Fase 2 completada (`Vogel.Server`: modelos MicroID, `MicroIdRoleAdminService`, `MockRoleAdminService`, `RolesController`).
- *2026-12-06:* Fase 3 completada (`Vogel.Client`: `chevron-up.svg`, `RolePrivilegeNodeViewModel`, `RolePrivilegeTreeNode`, `AdmRolePrivilegesModal`).
- *2026-12-06:* Fase 4 completada (`Vogel.Tests`: 5 nuevas pruebas agregadas; `dotnet build` 0 advertencias/0 errores; `dotnet test` 342/342 en verde).
- *2026-12-06:* Fase 5 completada (`vogel-infosec-guardian`: 0 Críticos, 0 Altos, 1 Medio en `chevron-up.svg` remediado → dictamen **APROBADO**).
- *2026-12-06:* Fase 6 completada (`vogel-qa-verifier`: **APROBADO** — `dotnet build` 0 errores/0 advertencias; `dotnet test` 342/342; `GET /icons/chevron-up.svg` `200 OK` (218 bytes); `GET /api/roles/1/privileges` sin token `401` con cabeceras de seguridad contra MicroID; flujo completo `GET`/`PUT` `sortOrderChanges`, rechazo `newSortOrder = -1` con `400` y persistencia verificados en modo `Mock`; `MICROID` intacto y sin procesos residuales).
- *2026-12-06:* Remediación de hallazgos de revisión UI: eliminada exposición del nombre de campo `sort_order` en la interfaz y mensajes de validación; reubicados los botones solo-ícono Subir/Bajar en la columna central entre los paneles Árbol y Permisos Granulares operando sobre el privilegio seleccionado.
