# Requerimiento: Paridad UX del Árbol de Privilegios en Administración de Roles

- **Issue:** #25 — *UX árbol de privilegios.*
- **Rama de trabajo:** `role-priv-tree-ux`
- **Módulo afectado:** `Vogel.Client` — Administración de Roles (`AdmRole` / diálogo *Ver Privilegios*) en comparación con Administración de Privilegios (`AdmPriv`).
- **Tipo de cambio:** Corrección UX / CSS Isolation y paridad visual-interactiva en Frontend Blazor.

---

## 1. Propósito y Diagnóstico Raíz

En **Administración de Roles** (`/admsec/role`), al abrir el diálogo flotante **Ver Privilegios** (`AdmRolePrivilegesModal`), los privilegios del sistema se presentan en forma de árbol mediante el componente recursivo `RolePrivilegeTreeNode`. Sin embargo, su apariencia y respuesta visual al interactuar difieren notablemente del árbol de **Administración de Privilegios** (`AdmPrivList` + `AdmPrivTreeNode`).

### Causa raíz identificada
Al inspeccionar ambos módulos se identificó un problema de **aislamiento CSS de Blazor (*CSS Isolation*)**:

1. En `AdmPriv`, todos los estilos del nodo recursivo (`.adm-priv-tree-item`, `.adm-priv-tree-children`, `.adm-priv-tree-drop-slot*`, `.adm-priv-tree-row*`, `.adm-priv-tree-row__select`, `.adm-priv-tree-row__title`, `.adm-priv-tree-row__badge*`) se encuentran correctamente declarados en `AdmPrivTreeNode.razor.css`.
2. En `AdmRole`, `RolePrivilegeTreeNode.razor.css` **únicamente** contiene las 3 reglas de `.adm-role-tree-drop-slot*`. El resto de los estilos del nodo (`.adm-role-tree-children`, `.adm-role-tree-item`, `.adm-role-tree-row*`, `.adm-role-tree-row__checkbox`, `.adm-role-tree-row__select`, `.adm-role-tree-row__title`, `.adm-role-tree-row__badge`) fueron declarados dentro del componente padre `AdmRolePrivilegesModal.razor.css` (sin `::deep`).
3. Debido al aislamiento CSS de Blazor, las reglas de `AdmRolePrivilegesModal.razor.css` se compilan con el atributo de ámbito del padre y **no aplican** al DOM renderizado por `RolePrivilegeTreeNode.razor`. Como consecuencia, el árbol de roles se renderiza en el navegador con estilos nativos sin formatear:
   - Listas `<ul>` anidadas con viñetas nativas y sangría por defecto (sin guía vertical punteada `border-left: 1px dashed #cbd5e1`).
   - Botones de selección `<button>` con aspecto nativo gris y borde de botón del navegador.
   - Ausencia de alineación `flex`, estados `:hover`, resaltado de nodo seleccionado (`--selected`), resaltado de destino de arrastre (`--dragover`), cursor `grab` (`--draggable`) y estilo de píldora en la etiqueta `Raíz`.

---

## 2. Alcance

### 2.1 Incluido
1. **Migración y alineación de estilos aislados en `RolePrivilegeTreeNode.razor.css`:**
   - Trasladar todas las reglas de nodo del árbol desde `AdmRolePrivilegesModal.razor.css` hacia `RolePrivilegeTreeNode.razor.css`.
   - Alinear exactamente los tokens visuales (márgenes, rellenos, colores, tipografía, bordes, líneas guía, estados `:hover`, `--selected`, `--dragover`, `--draggable`, *drop slots* y badges) con `AdmPrivTreeNode.razor.css`.
   - Estilizar de forma consistente la casilla de asignación (`.adm-role-tree-row__checkbox`, incluyendo estado `:disabled`).
2. **Limpieza de reglas muertas en `AdmRolePrivilegesModal.razor.css`:**
   - Eliminar las reglas inaplicables de nodos hijos (`.adm-role-tree-children`, `.adm-role-tree-item`, `.adm-role-tree-row*`, `.adm-role-tree-row__meta`) conservando únicamente `.adm-role-tree-root` (que sí pertenece al marcado de `AdmRolePrivilegesModal.razor`).
3. **Verificación de paridad funcional e interactiva del árbol:**
   - Confirmar que la selección de nodos, resaltado visual, *Drag & Drop* (reparenting sobre nodo, reparenting a raíz en `dropZoneRoot`, reordenamiento en *drop slots* antes/después), botones Subir/Bajar entre paneles, ordenamiento ascendente por `SortOrder` y prevención de ciclos se comporten de manera equivalente a `AdmPriv`.
   - Asegurar en `AdmRolePrivilegesModal.TryReparentNode` que soltar un nodo sobre su mismo padre actual no genere trabajo innecesario (guarda equivalente a `AdmPrivList.TryReparentNodeAsync`).
4. **Pruebas automatizadas y verificación E2E:**
   - Incorporar pruebas de regresión en `Vogel.Tests` verificando el aislamiento CSS correcto y el comportamiento del árbol en `AdmRolePrivilegesModal`.
   - Verificar visual e interactivamente en navegador (QA E2E) ambos árboles lado a lado (`AdmPriv` y `AdmRole -> Ver Privilegios`).

### 2.2 Fuera de alcance
- Modificación de contratos BFF (`Vogel.Server` / `Vogel.Shared`) o servicios de MicroID (no se requieren cambios de backend).
- Cambio del modelo de guardado diferido del modal de roles: en `AdmRolePrivilegesModal` los cambios de asociación, permisos granulares, jerarquía y orden continúan aplicándose al pulsar **Aceptar cambios** (y descartándose con **Cancelar**).
- Eliminación o rediseño de funcionalidades propias del diálogo de roles (casilla de asociación por privilegio, filtro de búsqueda interno, panel derecho de *Permisos Granulares*).

---

## 3. Diseño de UI y Paridad CSS

| Elemento / Estado | Referencia (`AdmPrivTreeNode.razor.css`) | Objetivo (`RolePrivilegeTreeNode.razor.css`) |
| --- | --- | --- |
| Contenedor de ítem | `.adm-priv-tree-item { margin-bottom: 0.2rem; }` | `.adm-role-tree-item { margin-bottom: 0.2rem; }` |
| Sublista de hijos | `list-style: none; margin: 0 0 0 0.55rem; padding: 0 0 0 1.35rem; border-left: 1px dashed #cbd5e1;` | Idéntico en `.adm-role-tree-children` |
| Drop slots | `height: 6px` / `--visible: 8px` / `--active: 10px (#2563eb)` | Idéntico en `.adm-role-tree-drop-slot*` |
| Fila de nodo | `display: flex; align-items: center; gap: 0.5rem; padding: 0.4rem 0.55rem; border-radius: 6px; border: 1px solid transparent; background: #ffffff;` | Idéntico en `.adm-role-tree-row` |
| Nodo arrastrable | `cursor: grab;` | Idéntico en `.adm-role-tree-row--draggable` |
| Hover | `background: #f1f5f9;` | Idéntico en `.adm-role-tree-row:hover` |
| Seleccionado | `background: #eff6ff; border-color: #93c5fd;` | Idéntico en `.adm-role-tree-row--selected` |
| DragOver destino | `background: #dbeafe; border-color: #2563eb;` | Idéntico en `.adm-role-tree-row--dragover` |
| Casilla de asignación | N/A en `AdmPriv` | `.adm-role-tree-row__checkbox { width: 16px; height: 16px; flex-shrink: 0; margin: 0; cursor: pointer; }` y `:disabled { cursor: not-allowed; opacity: 0.6; }` |
| Botón de selección | `flex: 1; background: transparent; border: none; padding: 0; text-align: left; display: flex; align-items: center; gap: 0.45rem; cursor: pointer; color: #0f172a;` | Idéntico en `.adm-role-tree-row__select` |
| Título del nodo | `font-size: 0.88rem; font-weight: 600;` | Idéntico en `.adm-role-tree-row__title` |
| Badge huérfano (`Raíz`) | `font-size: 0.68rem; font-weight: 700; padding: 0.08rem 0.42rem; border-radius: 999px; color: #92400e; background: #fef3c7;` | Idéntico en `.adm-role-tree-row__badge` |

---

## 4. Contratos BFF / MicroID y Arquitectura

- **Sin cambios en `Vogel.Shared` ni `Vogel.Server`.**
- **Plantilla desacoplada y modos `Api`/`Mock`:** Intactos.
- **Frontend Blazor (`Vogel.Client`):** Se mantiene estrictamente el patrón Code-Behind (`.razor`, `.razor.cs`, `.razor.css`) y la comunicación exclusiva con el BFF.

---

## 5. Requisitos de Seguridad de la Información (InfoSec)

Revisión obligatoria por `vogel-infosec-guardian`:
1. **Autorización RBAC intacta en DOM y código:** Los controles de organización jerárquica (`draggable`, *drop slots*, `dropZoneRoot`, botones Subir/Bajar) solo deben renderizarse y habilitarse cuando `CanReparent` sea verdadero (`CanModify` sobre roles + `IsSystemAdmin` + `Modify` sobre `/admsec/priv`).
2. **Modo solo lectura estricto:** Cuando `!CanModify`, las casillas de asociación y matriz de permisos deben permanecer deshabilitadas y no debe renderizarse el botón *Aceptar cambios*.
3. **No exposición de identificadores técnicos ni datos sensibles:** No deben mostrarse nombres técnicos de campos (`sort_order`, `id_parent`, etc.) en la interfaz.
4. **Cero superficies nuevas de XSS/inyección:** El cambio se limita a CSS aislado y lógica C# tipada sin `MarkupString` ni JS interop nuevo.

---

## 6. Criterios de Aceptación

- **CA-01 (Paridad visual del árbol):** En *Administración de Roles -> Ver Privilegios*, el árbol de privilegios se renderiza sin viñetas HTML nativas ni botones grises por defecto, mostrando líneas guía verticales punteadas (`border-left: 1px dashed #cbd5e1`), espaciado, tipografía y badges idénticos al árbol de *Administración de Privilegios*.
- **CA-02 (Estados visuales de interacción):** Al pasar el cursor (`:hover`), seleccionar un nodo (`--selected`), arrastrar sobre un nodo destino (`--dragover`) o sobre un *drop slot* (`--visible` / `--active`), el árbol de *Ver Privilegios* responde con el mismo feedback visual y cursor `grab` que *Administración de Privilegios*.
- **CA-03 (Aislamiento CSS limpio):** Todas las reglas `.adm-role-tree-*` que estilizan nodos hijos residen exclusivamente en `RolePrivilegeTreeNode.razor.css` y no quedan reglas huérfanas/muertas de nodos hijos en `AdmRolePrivilegesModal.razor.css`.
- **CA-04 (Comportamiento interactivo preservado):** Selección de nodo, marcado/desmarcado independiente de casillas, edición de permisos granulares, botones Subir/Bajar, *Drag & Drop* (reordenamiento y cambio de padre incluyendo zona Raíz), prevención de ciclos y guardado diferido con *Aceptar cambios* / *Cancelar* funcionan sin regresiones.
- **CA-05 (Restricción RBAC en DOM):** Usuarios sin permiso `Modify` sobre `/admsec/priv` no ven `dropZoneRoot`, botones Subir/Bajar, *drop slots* ni nodos arrastrables (`draggable="false"`), y las casillas respetan `CanModify`.
- **CA-06 (Pruebas, InfoSec y QA):** Todas las pruebas de `Vogel.Tests` (existentes y nuevas de regresión) compilan y pasan en verde, el dictamen de `vogel-infosec-guardian` es aprobatorio y `vogel-qa-verifier` valida visual y funcionalmente el árbol en ejecución real.
