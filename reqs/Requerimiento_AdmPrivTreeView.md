# Requerimiento: Vista de Árbol con Ordenamiento y Acciones en Administración de Privilegios (`AdmPriv`)

## 1. Propósito
Reemplazar la vista tabular tradicional de **Administración de Privilegios** (`/admsec/priv`, componente `AdmPrivList`) por una **vista en esquema de árbol jerárquico** consistente con la ventana `"Privilegios del Rol"`, adaptada al contexto del catálogo administrativo de privilegios:
- Al seleccionar un privilegio en el árbol **no se muestran permisos granulares** (exclusivos de la asociación con roles).
- Se habilitan los controles solo-ícono para **subir o bajar** la posición del privilegio seleccionado, **Drag & Drop** para reordenar entre hermanos o reasignar padre/raíz, con **guardado inmediato** contra el BFF.
- En el panel de detalle del privilegio seleccionado se muestran sus metadatos y los **botones de acción que antes aparecían en la lista** (**Editar**, **Ver detalle** y **Reactivar**, respetando estrictamente la matriz RBAC del módulo).

---

## 2. Alcance

### Incluido
- **Contratos compartidos (`Vogel.Shared`):**
  - Incorporar `SyncPrivilegesHierarchyRequestDto` (`ReparentChanges`, `SortOrderChanges` con validación `IValidatableObject`) y `SyncPrivilegesHierarchyResponseDto` (`IdSystem`, `Items`, `ReparentedCount`, `ReorderedCount`) en `PrivilegeAdminDtos.cs`.
  - Actualizar `MockDataService` para soportar `SyncPrivilegesHierarchyAsync` (validando sistema activo, privilegios activos, `NewSortOrder >= 0`, anti-ciclos y devolviendo los privilegios ordenados por `SortOrder`).
- **Backend BFF (`Vogel.Server`):**
  - Mapear `SortOrder` en `MicroIdPrivilegeAdminService.MapToAdminItemDto` y ordenar el catálogo en `ListPrivilegesAsync` por `(IdParent, SortOrder, GroupName, Title, Codename, IdPrivilege)`.
  - Extender `IPrivilegeAdminProviderService`, `MicroIdPrivilegeAdminService` y `MockPrivilegeAdminService` con `SyncHierarchyAsync(...)`.
  - Exponer `PUT /api/privileges/hierarchy` (y alias `api/v1/privileges/hierarchy`) en `PrivilegesController` con `[EnableRateLimiting("AdminMutation")]`, autenticación (`401`) y autorización *fail-closed* (`ISystemAdminAuthorizationService` + `PrivilegeAction.Modify` sobre `/admsec/priv`).
- **Frontend Blazor Code-Behind (`Vogel.Client`):**
  - Extender `IAdmPrivStateService` y `AdmPrivStateService` con `SyncHierarchyAsync(...)` y ordenamiento determinista por `SortOrder` en memoria.
  - Crear componente recursivo `AdmPrivTreeNode` (`.razor`, `.razor.cs`, `.razor.css`) sin checkboxes de rol, con soporte para nodos activos/inactivos, badge de estado (`Inactivo`) y huérfanos (`Raíz`), y *drop slots* de Drag & Drop condicionales (`CanModify`).
  - Rediseñar `AdmPrivList` (`.razor`, `.razor.cs`, `.razor.css`) bajo esquema de árbol:
    - **Panel izquierdo:** Árbol de privilegios respetando los filtros de `AdmPrivFilter` (Sistema, Estado, Título, Privilegio Padre) y zona `#dropZoneRoot` (`@if (CanModify)`).
    - **Columna central (`@if (CanModify)`):** Botones solo-ícono **Subir** (`icons/chevron-up.svg`) y **Bajar** (`icons/chevron-down.svg`) habilitados para el privilegio activo seleccionado según su posición entre hermanos.
    - **Panel derecho:** Detalle del privilegio seleccionado (Título, Código, Grupo, Acción, Padre, Estado, Orden — sin nombres técnicos de campos de BD) y botones de acción según estado y RBAC:
      - Activo + `CanModify`: botón solo-ícono **Editar** (`icons/edit.svg`).
      - Activo + `!CanModify && CanRead`: botón solo-ícono **Ver detalle** (`icons/view.svg`).
      - Inactivo + `CanCreate`: botón solo-ícono **Reactivar** (`icons/reactivate.svg`) con protección contra doble clic.
    - **Guardado inmediato:** Cada clic en Subir/Bajar o soltado de Drag & Drop persiste de inmediato contra `PUT /api/privileges/hierarchy`, bloqueando acciones concurrentes mientras se completa la operación y actualizando el árbol con la respuesta del BFF.

### Fuera de Alcance
- Cambios en `AdmPrivForm` (`/admsec/priv/create`, `/admsec/priv/edit`), `AdmPrivInfo`, `AdmPrivCapture` o `AdmPrivFilter`.
- Edición de permisos granulares (exclusivos de `AdmRolePrivilegesModal`).

---

## 3. Diseño UI y Comportamiento

### 3.1 Interacción con Filtros (`AdmPrivFilter`)
- `AdmPrivFilter` conserva sus filtros (Sistema, Estado `A`/`I`/`ALL`, Título, Privilegio Padre).
- Al construir el árbol en `AdmPrivList`:
  - Se muestran los privilegios que cumplen el filtro activo; cuando existe filtro por Título, se incluyen en el árbol sus ancestros disponibles (para preservar el contexto jerárquico) o se muestran en raíz si el padre no está disponible en el conjunto cargado.
  - Los privilegios inactivos se muestran con indicador visual `Inactivo` y **no** pueden ser arrastrados ni reordenados (solo reactivados si `CanCreate`).

### 3.2 Guardado Inmediato de Orden y Jerarquía
- **Subir / Bajar:** Toma los hermanos activos del mismo `IdParent` ordenados por `SortOrder`, intercambia el nodo seleccionado con el hermano adyacente, calcula la reindexación secuencial (`0, 1, 2, ...`) y envía solo el delta (`SortOrderChanges`) a `PUT /api/privileges/hierarchy`.
- **Drag & Drop:**
  - Soltar en *drop slot* (antes/después de un hermano activo): calcula el nuevo `IdParent` (si cambió) y la nueva secuencia `SortOrder`, valida anti-ciclos en cliente y envía el delta (`ReparentChanges` + `SortOrderChanges`) de inmediato.
  - Soltar sobre un nodo activo: reasigna `IdParent` al nodo destino (validando anti-ciclos) y envía `ReparentChanges` de inmediato.
  - Soltar sobre `#dropZoneRoot`: reasigna `IdParent = 0` y envía `ReparentChanges` de inmediato.
- Ante error del BFF (`400`/`403`/`422`/`502`), se muestra la alerta sanitizada en `AdmPrivList` y el árbol mantiene el último estado consistente confirmado por el servidor.

---

## 4. Requisitos de Seguridad de la Información (InfoSec)
1. **Autorización *Fail-Closed* (OWASP A01):**
   - `PUT /api/privileges/hierarchy` exige token (`401`), administrador de sistema autorizado para `targetSystemId` (`403`) y `PrivilegeAction.Modify` sobre `/admsec/priv` (`403`).
   - En Frontend, los controles de Subir/Bajar, `#dropZoneRoot`, *drop slots* y botones Editar/Ver/Reactivar se envuelven en `@if (...)` para no existir en el DOM sin permiso.
2. **Validación de Entrada, Anti-BOLA/IDOR y Anti-Ciclos:**
   - Validar pertenencia de todos los `IdPrivilege` y `NewIdParent` al `effectiveSystemId`, estado activo (`Status == "A"`), `NewSortOrder >= 0`, límite `MaxPrivilegesPerSync` (200), ausencia de duplicados y grafo acíclico (`422`).
3. **Sin Exposición Técnica ni XSS:**
   - Cero `MarkupString`, cero nombres técnicos de columnas/campos (como `sort_order` o `id_parent`) en textos visibles o mensajes de error; todos los íconos provienen de `wwwroot/icons/*.svg`.

---

## 5. Criterios de Aceptación
- **CA-01:** `AdmPrivList` renderiza el catálogo de privilegios en esquema de árbol ordenado por `SortOrder` ascendente (sin `ListViewFrame` tabular y sin checkboxes de permisos granulares).
- **CA-02:** Al seleccionar un privilegio en el árbol, el panel derecho muestra sus metadatos y los botones correspondientes según estado y permisos RBAC: Editar (`CanModify` y activo), Ver detalle (`!CanModify && CanRead` y activo) o Reactivar (`CanCreate` e inactivo).
- **CA-03:** Cuando `CanModify` es verdadero, la columna central entre el árbol y el panel derecho muestra los botones solo-ícono Subir (`chevron-up.svg`) y Bajar (`chevron-down.svg`), habilitados solo para privilegios activos según su posición entre hermanos; cuando `!CanModify`, dichos botones y las zonas de Drag & Drop no existen en el DOM.
- **CA-04:** Pulsar Subir/Bajar o soltar mediante Drag & Drop (entre hermanos, sobre otro nodo o en `#dropZoneRoot`) guarda inmediatamente vía `PUT /api/privileges/hierarchy`, previene ciclos y actualiza el árbol con la respuesta del BFF.
- **CA-05:** `PUT /api/privileges/hierarchy` aplica autorización fail-closed (`401`/`403`), anti-BOLA/IDOR (`422`), anti-ciclos (`422`), validación `NewSortOrder >= 0` (`400`) y opera en paridad entre `Api` (MicroID) y `Mock`.
- **CA-06:** No se exponen nombres técnicos de campos de base de datos en la interfaz ni en mensajes de error.
- **CA-07:** `dotnet build Vogel.slnx` compila con `0` errores y `0` advertencias, y `dotnet test Vogel.slnx --no-build` supera el 100% de las pruebas.
- **CA-08:** Auditoría InfoSec (`vogel-infosec-guardian`) y QA End-to-End (`vogel-qa-verifier`) aprobados contra MicroID y modo `Mock`.
