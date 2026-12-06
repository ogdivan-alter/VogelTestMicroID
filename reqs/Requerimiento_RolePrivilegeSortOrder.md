# Requerimiento: Ordenamiento de Privilegios por `sort_order` en Edición de Roles

## 1. Propósito
Habilitar en `VogelTestMicroID` la organización y el ordenamiento de los privilegios por su atributo `sort_order` al editar un rol (modal **"Privilegios del Rol"** / `AdmRolePrivilegesModal`), permitiendo al usuario autorizado reubicar cada privilegio mediante:
1. Un par de botones de **incremento y decremento (subir / bajar)** en formato **solo ícono**.
2. **Drag & Drop** (tanto para reordenar entre privilegios hermanos como para reasignar su padre jerárquico o moverlo a la raíz).

MicroID ya expone y persiste el atributo `sort_order` (`INTEGER NOT NULL DEFAULT 0`, `sort_order >= 0`) en los endpoints `/priv/list`, `/priv/get`, `/priv/create`, `/priv/update`, `/role/listpriv` y `/role/oplistpriv`.

---

## 2. Alcance

### Incluido
- **Contratos compartidos (`Vogel.Shared`):**
  - Exponer `SortOrder` en `RolePrivilegeNodeDto` y `PrivilegeAdminItemDto`.
  - Incorporar `PrivilegeSortOrderItemDto` (`IdPrivilege`, `NewSortOrder >= 0`), la propiedad `SortOrderChanges` en `SyncRolePrivilegesRequestDto` (con sus validaciones en `Validate(...)`) y `ReorderedCount` en `SyncRolePrivilegesResponseDto`.
  - Actualizar `MockDataService` para almacenar, ordenar por `SortOrder` y persistir `SortOrderChanges` en `SyncRolePrivilegesAsync`.
- **Backend BFF (`Vogel.Server`):**
  - Incorporar `sort_order` en `MicroIdPrivilegeDetailResponse`, `MicroIdCreatePrivilegeRequest`, `MicroIdUpdatePrivilegeRequest` y `MicroIdRolePrivilegeItemResponse`.
  - Actualizar `MicroIdRoleAdminService` para mapear `SortOrder`, ordenar los nodos por `(IdParent, SortOrder, GroupName, Title, Codename, IdPrivilege)` y aplicar `SortOrderChanges` (combinando en una sola llamada a `POST priv/update` cuando coincida con `ReparentChanges` sobre el mismo `IdPrivilege`).
  - Extender la autorización fail-closed en `RolesController.SyncPrivileges` (`PUT /api/roles/{id}/privileges`) para exigir el permiso `PrivilegeAction.Modify` sobre `/admsec/priv` también cuando `SortOrderChanges` contenga cambios.
- **Frontend Blazor (`Vogel.Client`):**
  - Agregar el ícono `Vogel.Client/wwwroot/icons/chevron-up.svg` siguiendo el catálogo oficial (`24x24`, `stroke="#ffffff"`, `stroke-width="2"`).
  - Actualizar `RolePrivilegeNodeViewModel`, `RolePrivilegeTreeNode` (`.razor` / `.razor.cs`) y `AdmRolePrivilegesModal` (`.razor` / `.razor.cs` / `.razor.css`):
    - Ordenar siempre el árbol por `SortOrder` ascendente (con desempates deterministas por `GroupName`, `Title`, `Codename`, `IdPrivilege`).
    - Renderizar un par de botones solo-ícono **Subir** (`chevron-up.svg`) y **Bajar** (`chevron-down.svg`) en una columna central **entre los dos paneles** (árbol de privilegios y permisos granulares) únicamente cuando `CanReparent` sea verdadero (ausentes del DOM si no tiene permiso), habilitados según el privilegio seleccionado.
    - Deshabilitar **Subir** cuando el privilegio seleccionado sea el primer hermano (o no haya selección) y **Bajar** cuando sea el último hermano de su nivel.
    - No exponer nombres técnicos de campos (como `sort_order`) en textos ni mensajes visibles en la interfaz.
    - Habilitar zonas de soltado (*drop slots*) antes de cada nodo y al final de cada lista de hermanos para reordenar mediante Drag & Drop (además de mantener el Drag & Drop sobre filas para cambiar de padre y sobre `#dropZoneRoot` para mover a raíz).
    - Mostrar el valor actual de `SortOrder` en el panel de detalle del nodo seleccionado y reflejar los cambios pendientes en el resumen inferior antes de pulsar **Aceptar cambios**.

### Fuera de Alcance
- Edición manual numérica de `sort_order` desde el formulario CRUD individual `AdmPrivForm`.
- Cambios en el ordenamiento de `MainMenu` o `SecondaryMenu` (ya gobernados por el orden devuelto por MicroID en autenticación).

---

## 3. Diseño de Arquitectura, Contratos e Interfaz

### 3.1 Contratos BFF ↔ MicroID
- **Lectura (`GET /api/roles/{id}/privileges`):**
  - `MicroIdRoleAdminService.GetRolePrivilegesTreeAsync` consulta `POST role/listpriv` y `POST role/oplistpriv`, mapea `sort_order` a `RolePrivilegeNodeDto.SortOrder` y ordena los ítems por `IdParent`, `SortOrder`, `GroupName`, `Title`, `Codename`, `IdPrivilege`.
- **Sincronización (`PUT /api/roles/{id}/privileges`):**
  - `SyncRolePrivilegesRequestDto` acepta `AddPrivileges`, `UpdatePrivileges`, `RemovePrivilegeIds`, `ReparentChanges` y `SortOrderChanges`.
  - Si `ReparentChanges` o `SortOrderChanges` tienen elementos, `RolesController` verifica `PrivilegeAction.Modify` sobre `/admsec/priv` antes de invocar al proveedor.
  - `MicroIdRoleAdminService.SyncRolePrivilegesAsync` valida que cada `IdPrivilege` pertenezca al sistema activo del rol, que `NewSortOrder >= 0`, y consolida las actualizaciones de `id_parent` y/o `sort_order` vía `POST priv/update`.

### 3.2 Comportamiento en UI (`AdmRolePrivilegesModal` y `RolePrivilegeTreeNode`)
- **Reubicación con botones Subir / Bajar:**
  - Al pulsar **Subir** o **Bajar** sobre un nodo, se toma la lista ordenada de hermanos en su mismo `IdParent`, se intercambia con el hermano inmediatamente anterior o posterior y se reindexa `SortOrder = 0, 1, 2, ...` secuencialmente para garantizar consistencia incluso cuando los registros iniciales tengan `sort_order = 0`.
- **Reubicación con Drag & Drop:**
  - Soltar sobre la **franja entre nodos** (*drop slot* anterior o posterior): ubica el nodo arrastrado en esa posición exacta (cambiando su `IdParent` al del nivel destino si venía de otro padre, validando prevención de ciclos) y reindexa `SortOrder = 0, 1, 2, ...` en el nivel destino.
  - Soltar **sobre una fila de nodo**: mantiene la reasignación como hijo de ese nodo (`TryReparentNode`).
  - Soltar **sobre `#dropZoneRoot`**: mantiene la reasignación a la raíz (`IdParent = 0`).
- **Guardado diferido:** Todos los cambios se acumulan en memoria (`PendingSortOrderChanges`, `PendingReparentChanges`, etc.) y se persisten al pulsar **Aceptar cambios**.

---

## 4. Requisitos de Seguridad de la Información (InfoSec)
1. **Autorización Fail-Closed (OWASP A01):**
   - `PUT /api/roles/{id}/privileges` debe rechazar con `403 Forbidden` cualquier solicitud que incluya `SortOrderChanges` si el usuario no posee `Modify` sobre `/admsec/priv` (además de `Modify` sobre `/admsec/role` y rol de administrador de sistema).
   - En Frontend, los botones Subir/Bajar y los *drop slots* deben estar envueltos en `@if (CanReparent)` para no existir en el HTML/DOM cuando el usuario carezca de permiso.
2. **Validación de Entrada y Prevención BOLA/IDOR:**
   - Validar `IdPrivilege > 0`, `NewSortOrder >= 0` (alineado con `ck_privilege_sort_order` de MicroID), unicidad de `IdPrivilege` en `SortOrderChanges`, límite `MaxPrivilegesPerSync` y pertenencia activa de cada privilegio al `id_system` del rol.
3. **Code-Behind y Prevención XSS:**
   - Sin HTML crudo ni `MarkupString`; botones solo-ícono con `<img src="icons/chevron-up.svg" ... />` y `<img src="icons/chevron-down.svg" ... />`, `title` y `aria-label` accesibles.

---

## 5. Criterios de Aceptación
- **CA-01:** Al abrir **"Privilegios del Rol"**, el árbol se muestra ordenado por `SortOrder` ascendente dentro de cada nivel jerárquico (y desempate determinista).
- **CA-02:** Si el usuario cumple `CanReparent`, entre los dos paneles (árbol y permisos) se muestran los botones solo-ícono **Subir** y **Bajar** para el privilegio seleccionado (sin botones por fila ni nombres técnicos de campo en la UI), deshabilitando Subir si es el primero y Bajar si es el último de su nivel.
- **CA-03:** Si el usuario no cumple `CanReparent`, ni los botones Subir/Bajar ni las zonas de Drag & Drop existen en el DOM.
- **CA-04:** Pulsar Subir o Bajar reubica el privilegio inmediatamente en memoria, actualiza `SortOrder` secuencialmente (`>= 0`) y habilita el guardado diferido en **Aceptar cambios**.
- **CA-05:** Arrastrar un privilegio a una zona entre hermanos lo reubica en esa posición (actualizando `SortOrder` y, si aplica, `IdParent` con validación anti-ciclos); arrastrar sobre un nodo o sobre `#dropZoneRoot` conserva el comportamiento de cambio de padre.
- **CA-06:** `PUT /api/roles/{id}/privileges` con `SortOrderChanges` exige permiso `Modify` sobre `/admsec/priv` (`403` si falta), valida `NewSortOrder >= 0` y pertenencia al sistema, y persiste `sort_order` en MicroID (`POST priv/update`) y en `MockDataService`.
- **CA-07:** `dotnet build Vogel.slnx` compila con 0 errores y 0 advertencias, y `dotnet test Vogel.slnx --no-build` supera el 100% de las pruebas.
- **CA-08:** Verificación End-to-End contra MicroID (`http://localhost:8021`) y modo `Mock` sin regresiones ni artefactos temporales.
