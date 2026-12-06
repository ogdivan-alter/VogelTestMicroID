# Plan de Implementación: Vista de Árbol con Ordenamiento y Acciones en Administración de Privilegios (`AdmPriv`)

## Tablero General

| Fase | Descripción | Estado |
|---|---|---|
| Fase 1 | Contratos compartidos (`Vogel.Shared`) y `MockDataService` | `[x]` Completada |
| Fase 2 | Backend BFF (`Vogel.Server`: `IPrivilegeAdminProviderService`, `Api`/`Mock`, `PrivilegesController`) | `[x]` Completada |
| Fase 3 | Frontend Blazor Code-Behind (`Vogel.Client`: `AdmPrivStateService`, `AdmPrivTreeNode`, `AdmPrivList`) | `[x]` Completada |
| Fase 4 | Pruebas Unitarias (`Vogel.Tests`) y compilación limpia | `[x]` Completada |
| Fase 5 | Auditoría InfoSec (`vogel-infosec-guardian`) | `[x]` Completada |
| Fase 6 | Verificación QA End-to-End contra MicroID y Mock (`vogel-qa-verifier`) | `[x]` Completada |

---

## Fase 1: Contratos Compartidos (`Vogel.Shared`) y `MockDataService`
- `[x]` **T1.1:** Agregar `SyncPrivilegesHierarchyRequestDto` (con `IValidatableObject`) y `SyncPrivilegesHierarchyResponseDto` en `Vogel.Shared/DTOs/PrivilegeAdminDtos.cs`.
- `[x]` **T1.2:** Implementar `SyncPrivilegesHierarchyAsync` en `MockDataService` (validando sistema activo, privilegios activos, anti-ciclos, `NewSortOrder >= 0` y ordenamiento por `SortOrder`).

## Fase 2: Backend BFF (`Vogel.Server`)
- `[x]` **T2.1:** Extender `IPrivilegeAdminProviderService` con `SyncPrivilegesHierarchyResult` y `SyncHierarchyAsync(...)`.
- `[x]` **T2.2:** Mapear `SortOrder` en `MicroIdPrivilegeAdminService.MapToAdminItemDto`, ordenar `ListPrivilegesAsync` por `SortOrder` e implementar `SyncHierarchyAsync` (ownership/sistema, anti-ciclos y consolidación hacia `POST priv/update`).
- `[x]` **T2.3:** Actualizar `MockPrivilegeAdminService` para ordenar por `SortOrder` e implementar `SyncHierarchyAsync` de forma thread-safe.
- `[x]` **T2.4:** Agregar `PUT /api/privileges/hierarchy` en `PrivilegesController` con `[EnableRateLimiting("AdminMutation")]` y autorización fail-closed (`PrivilegeAction.Modify` sobre `/admsec/priv`).

## Fase 3: Frontend Blazor Code-Behind (`Vogel.Client`)
- `[x]` **T3.1:** Extender `IAdmPrivStateService` y `AdmPrivStateService` con `SyncHierarchyAsync(...)` y ordenamiento por `SortOrder`.
- `[x]` **T3.2:** Crear componente recursivo `AdmPrivTreeNode` (`.razor`, `.razor.cs`, `.razor.css`) con soporte de selección, badges (`Inactivo`, `Raíz`) y Drag & Drop condicional (`CanModify`, solo activos).
- `[x]` **T3.3:** Rediseñar `AdmPrivList` (`.razor`, `.razor.cs`, `.razor.css`) en esquema de árbol con columna central Subir/Bajar solo-ícono (`chevron-up.svg`/`chevron-down.svg`), panel derecho de detalle + botones Editar/Ver/Reactivar según RBAC y guardado inmediato ante Subir/Bajar/Drag & Drop.

## Fase 4: Pruebas Unitarias (`Vogel.Tests`)
- `[x]` **T4.1:** Agregar pruebas en `PrivilegesControllerTests` y `PrivilegeAdminServicesTests` para `PUT /api/privileges/hierarchy` (`401`, `403`, `400`, `422` ciclo/BOLA, `200` `Api` y `Mock`) y mapeo/ordenamiento de `SortOrder`.
- `[x]` **T4.2:** Agregar/actualizar pruebas cliente (`AdmPrivStateServiceTests` y pruebas de renderizado/interacción de `AdmPrivList`) validando árbol por `SortOrder`, ausencia de permisos granulares, botones Subir/Bajar entre paneles, botones Editar/Ver/Reactivar según RBAC, ausencia en DOM sin permiso, guardado inmediato y cero exposición de nombres técnicos.
- `[x]` **T4.3:** Ejecutar `dotnet build Vogel.slnx` (0 errores, 0 advertencias) y `dotnet test Vogel.slnx --no-build` (100% superado).

## Fase 5: Auditoría InfoSec
- `[x]` **T5.1:** Invocar a `vogel-infosec-guardian` para auditar `PUT /api/privileges/hierarchy`, autorización fail-closed, anti-BOLA/IDOR, anti-ciclos, ausencia en DOM y ausencia de XSS/exposición técnica.
- `[x]` **T5.2:** Aplicar remediaciones si existieran hallazgos.

## Fase 6: Verificación QA End-to-End
- `[x]` **T6.1:** Invocar a `vogel-qa-verifier` para validar compilación, pruebas unitarias y flujo End-to-End contra MicroID (`http://localhost:8021`) y modo `Mock`.
- `[x]` **T6.2:** Registrar resultados observados en el seguimiento del plan.

---

## Registro de Seguimiento
- *2026-12-06:* Creación de rama `adm-priv-tree-view` desde `origin/main` y generación de documentos de requerimiento y plan para aprobación.
- *2026-12-06:* Fase 1 completada (`Vogel.Shared`: `SyncPrivilegesHierarchyRequestDto`/`ResponseDto`, `IMockDataService`, `MockDataService` + `SortOrder` en `CloneAdminPrivilegeItem`).
- *2026-12-06:* Fase 2 completada (`Vogel.Server`: `IPrivilegeAdminProviderService`, `MicroIdPrivilegeAdminService`, `MockPrivilegeAdminService`, `PrivilegesController` `PUT /api/privileges/hierarchy`).
- *2026-12-06:* Fase 3 completada (`Vogel.Client`: `AdmPrivStateService.SyncHierarchyAsync`, `AdmPrivTreeNodeViewModel`, `AdmPrivTreeNode`, `AdmPrivList` en esquema de árbol con guardado inmediato).
- *2026-12-06:* Fase 4 completada (`Vogel.Tests`: 8 nuevas pruebas en `PrivilegesControllerTests`, `PrivilegeAdminServicesTests` y `AdmPrivTreeViewClientTests`; `dotnet build -c Release` 0 errores/0 advertencias; `dotnet test` 350/350 en verde).
- *2026-12-06:* Fase 5 completada (`vogel-infosec-guardian`: **APROBADO** — 0 Críticos, 0 Altos, 0 Medios; aplicado refuerzo Bajo de duplicados y filtro `IdSystem` en `SyncHierarchyAsync`).
- *2026-12-06:* Fase 6 completada (`vogel-qa-verifier`: **APROBADO** — `dotnet build -c Release` 0 errores/0 advertencias; `dotnet test` 350/350; modo `Api`: `PUT /api/privileges/hierarchy` sin token `401` + cabeceras de seguridad, `GET /admsec/priv` `200 OK`; modo `Mock`: login `200`, `GET /api/privileges` con `sortOrder`, `PUT /api/privileges/hierarchy` `reorderedCount=2` persistido, `newSortOrder=-1` -> `400`, autorreferencia -> `400`, ciclo jerárquico -> `422`; `MICROID` limpio y 0 procesos residuales).
