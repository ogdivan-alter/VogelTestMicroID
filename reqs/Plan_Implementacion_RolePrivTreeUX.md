# Plan de Implementación: Paridad UX del Árbol de Privilegios en Administración de Roles

- **Issue:** #25 — *UX árbol de privilegios.*
- **Rama:** `role-priv-tree-ux`
- **Requerimiento asociado:** `reqs/Requerimiento_RolePrivTreeUX.md`

---

## Tablero de Seguimiento General

| Fase | Descripción | Estado | Responsable |
| --- | --- | --- | --- |
| Fase 1 | Corrección de aislamiento CSS y paridad visual/interactiva del árbol en `AdmRole` | `[x]` Completada | Desarrollo Frontend (`Vogel.Client`) |
| Fase 2 | Pruebas unitarias y de regresión de componentes (`Vogel.Tests`) | `[x]` Completada | Desarrollo / Testing |
| Fase 3 | Auditoría de Seguridad de la Información (InfoSec) | `[x]` Completada | `vogel-infosec-guardian` |
| Fase 4 | Verificación QA End-to-End (funcional y visual comparativa en navegador) | `[x]` Completada | `vogel-qa-verifier` |

---

## Fase 1: Corrección de Aislamiento CSS y Paridad Visual/Interactiva (`Vogel.Client`)

- `[x]` **T1.1** Actualizar `Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmRole/RolePrivilegeTreeNode.razor.css` incorporando todas las reglas de estilo del nodo recursivo (`.adm-role-tree-item`, `.adm-role-tree-children`, `.adm-role-tree-row`, `.adm-role-tree-row--draggable`, `.adm-role-tree-row:hover`, `.adm-role-tree-row--selected`, `.adm-role-tree-row--dragover`, `.adm-role-tree-row__checkbox` y `:disabled`, `.adm-role-tree-row__select`, `.adm-role-tree-row__title`, `.adm-role-tree-row__badge`) alineadas con `AdmPrivTreeNode.razor.css`.
- `[x]` **T1.2** Limpiar `Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmRole/AdmRolePrivilegesModal.razor.css` eliminando las reglas inaplicables/huérfanas de nodos hijos (`.adm-role-tree-children`, `.adm-role-tree-item`, `.adm-role-tree-row*`, `.adm-role-tree-row__meta`) y conservando únicamente `.adm-role-tree-root`.
- `[x]` **T1.3** Revisar `Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmRole/AdmRolePrivilegesModal.razor.cs` y agregar la guarda de no-op en `TryReparentNode` cuando `draggedNode.IdParent == normalizedParent` (equivalente a `AdmPrivList.TryReparentNodeAsync`).
- `[x]` **T1.4** Compilar la solución completa (`dotnet build`) verificando cero errores y cero advertencias nuevas.

---

## Fase 2: Pruebas Automatizadas y de Regresión (`Vogel.Tests`)

- `[x]` **T2.1** Agregar pruebas de regresión en `Vogel.Tests/Client/AdmUserRolesAndRolePrivilegesClientTests.cs` verificando:
  - Que `RolePrivilegeTreeNode.razor.css` contiene las reglas aisladas requeridas para el árbol (`.adm-role-tree-children`, `.adm-role-tree-row`, `.adm-role-tree-row--selected`, `.adm-role-tree-row__select`, `.adm-role-tree-row__badge`, `.adm-role-tree-row__checkbox`) y que `AdmRolePrivilegesModal.razor.css` no duplica reglas huérfanas de nodos hijos.
  - Que `TryReparentNode` retorna `false` sin modificar estado cuando el padre destino es igual al padre actual.
- `[x]` **T2.2** Ejecutar `dotnet test` sobre toda la suite de `Vogel.Tests` y confirmar 100% de pruebas en verde.

---

## Fase 3: Auditoría de Seguridad de la Información (`vogel-infosec-guardian`)

- `[x]` **T3.1** Ejecutar revisión obligatoria con `vogel-infosec-guardian` validando que las restricciones RBAC (`CanModify`, `CanReparent`), aislamiento en DOM, ausencia de fuga de nombres técnicos y superficie de ataque permanezcan intactas.
- `[x]` **T3.2** Resolver cualquier hallazgo reportado (si existiera) hasta obtener dictamen aprobatorio.

---

## Fase 4: Verificación QA End-to-End (`vogel-qa-verifier`)

- `[x]` **T4.1** Ejecutar verificación E2E con `vogel-qa-verifier` en la aplicación en ejecución:
  - Comparar visualmente el árbol en `/admsec/priv` (*Administración de Privilegios*) contra el árbol en `/admsec/role` -> editar rol -> *Ver Privilegios*.
  - Validar ausencia de viñetas nativas y botones sin estilo, presencia de líneas punteadas de jerarquía, hover, selección resaltada, badges `Raíz`, cursor `grab`, *drop slots*, *Drag & Drop* (reparenting y reordenamiento) y botones Subir/Bajar.
  - Validar asignación por checkbox, permisos granulares, *Cancelar* y *Aceptar cambios*, así como la restricción RBAC para usuarios sin `Modify` en privilegios.
- `[x]` **T4.2** Registrar evidencia final de cumplimiento de `CA-01` a `CA-06`.

---

## Registro de Seguimiento

| Fecha | Fase / Tarea | Evento / Resultado |
| --- | --- | --- |
| 2026-12-06 | Levantamiento | Issue #25 analizado, rama `role-priv-tree-ux` creada desde `origin/main` y documentación formalizada en `reqs/`. |
| 2026-12-06 | Fase 1 | Reglas CSS del nodo movidas a `RolePrivilegeTreeNode.razor.css` en paridad con `AdmPrivTreeNode.razor.css`, eliminadas reglas huérfanas de `AdmRolePrivilegesModal.razor.css` y agregada guarda no-op en `TryReparentNode`. |
| 2026-12-06 | Fase 2 | Agregadas 2 pruebas de regresión en `AdmUserRolesAndRolePrivilegesClientTests.cs` (`dotnet build -c Release` 0 errores/0 advertencias; `dotnet test` 381/381 en verde). |
| 2026-12-06 | Fase 3 | `vogel-infosec-guardian`: **APROBADO** (0 Críticos, 0 Altos, 0 Medios, 0 Bajos; restricciones RBAC en DOM, ausencia de XSS/estilos inline e integridad de `MICROID` verificados). |
| 2026-12-06 | Fase 4 | `vogel-qa-verifier`: **APROBADO** (`dotnet build -c Release` 0 errores/0 advertencias; `dotnet test` 381/381; bundle CSS Isolation `Vogel.Client.5emhc1n7sb.bundle.scp.css` `200 OK` confirmando las 7 reglas de `RolePrivilegeTreeNode` compiladas bajo el mismo scope `b-anf2mpobqb`; `/admsec/role/edit` y `/admsec/priv` `200 OK`; modo `Mock` validado con login, `GET` y `PUT /api/roles/1/privileges` `200 OK` con cabeceras de seguridad; `MICROID` limpio y 0 procesos residuales). |
