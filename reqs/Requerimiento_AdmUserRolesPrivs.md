# Requerimiento Funcional y Técnico: Asignación de Roles a Usuarios y Privilegios a Roles (`AdmUser` / `AdmRole`)

- **Módulos involucrados:** `AdmUser` (`/admsec/user`) y `AdmRole` (`/admsec/role`) — Administración de Seguridad (`VogelTestMicroID`)
- **Rama Git:** `adm-user-roles-privs` (creada desde `main` @ `07ad56a`)
- **Fecha:** 2026-12-04
- **Estado:** Pendiente de aprobación del usuario

---

## 1. Propósito

Habilitar en `VogelTestMicroID` la administración completa de las dos relaciones principales de autorización RBAC del ecosistema MicroID, manteniendo el desacoplamiento BFF (`Api` / `Mock`), la estética y patrones de `AdmUserSystemsModal`, y el principio de menor privilegio:

1. **Asignación de Roles a Usuarios (`AdmUserForm` → botón `"Ver Roles"`):** Permitir a los administradores de cualquier sistema asignar y desasignar roles activos a un usuario mediante un diálogo modal dual-list (`Roles Asignados` / `Roles Disponibles`), tanto al editar un usuario existente como al crear uno nuevo.
2. **Asignación de Privilegios a Roles (`AdmRoleForm` → botón `"Ver Privilegios"`):** Permitir a los administradores asociar y desasociar privilegios activos del sistema del rol mediante un diálogo modal con **árbol jerárquico**, **gestión de permisos granulares (7 verbos)** y **reasignación de padre (`id_parent`) vía Drag & Drop** (incluyendo mover a raíz), con persistencia diferida al confirmar los cambios.

---

## 2. Alcance

### 2.1 Incluido

#### A. Módulo `AdmUser` — Botón `"Ver Roles"` y Modal `AdmUserRolesModal`
- Botón **"Ver Roles"** en `AdmUserForm.razor` (ícono `icons/roles.svg`), visible para usuarios administradores (`SessionState.IsSystemAdmin`) en **todos los sistemas** (no restringido a `MICROID`), únicamente cuando:
  - En **modo edición** (`/admsec/user/edit`): el usuario editado está activo (`!IsDeactivated && !LoadFailed`) y el administrador tiene permiso **`Modify`** sobre `/admsec/user`.
  - En **modo creación** (`/admsec/user/create`): `!LoadFailed` y el administrador tiene permiso **`Create`** sobre `/admsec/user` (si selecciona un usuario existente vía búsqueda predictiva, aplica permiso `Modify` o `Create` según corresponda al flujo de enroll; en creación nueva opera en modo borrador con badge/contador de roles seleccionados).
  - **Nunca visible** en modo consulta/solo lectura (`Read` sin `Modify` ni `Create`).
- Diálogo modal flotante **`AdmUserRolesModal`** consistente con `AdmUserSystemsModal`:
  - Dos paneles: **`Roles Asignados`** (izquierda) y **`Roles Disponibles`** (derecha), cada uno con contador y filtro de búsqueda local (por código y nombre).
  - Solo muestra **roles activos (`status = 'A'`)** del **sistema donde el administrador inició sesión**.
  - Franja central con botones solo-ícono SVG (`<` Asociar / `>` Desasociar) con `title` y `aria-label`.
  - Resumen de cambios pendientes (`+N a asignar / -M a desasignar`) y persistencia diferida al pulsar **"Aceptar cambios"** (descartando cambios al pulsar **"Cancelar"** o tecla `Esc`).
  - **En edición:** al pulsar `"Aceptar cambios"`, envía la sincronización al BFF (`PUT /api/users/{id}/roles`). En `MICROID`, si el usuario aún no estaba asociado en `user_system`, MicroID lo auto-asocia validando compatibilidad de `sysauth`; si `sysauth` es incompatible, se muestra el error funcional devuelto por el BFF dentro del modal sin cerrar.
  - **En creación nueva:** al abrir `"Ver Roles"`, consulta los roles activos asignables del sistema actual (`GET /api/users/assignable-roles`) y guarda la selección en borrador en `AdmUserForm` al pulsar `"Aceptar cambios"` (mostrando contador en el botón, ej. `Ver Roles (2)`). Al guardar el nuevo usuario (`POST /api/users`) y obtener su `IdUser`, el cliente invoca `PUT /api/users/{idUser}/roles` con los roles seleccionados. Si la creación tuvo éxito pero la asignación de roles falla (total o parcialmente), se informa claramente al usuario que el usuario fue creado (con su `IdUser`) y que la asignación de roles presentó error, sin perder trazabilidad.
- Soporte completo en ambos proveedores BFF: **`Api` (MicroID)** y **`Mock` (`IMockDataService`)**.

#### B. Módulo `AdmRole` — Botón `"Ver Privilegios"` y Modal `AdmRolePrivilegesModal`
- Botón **"Ver Privilegios"** en `AdmRoleForm.razor` (ícono `icons/privileges.svg`), visible **únicamente en modo edición** (`/admsec/role/edit`) de un **rol activo** (`!IsDeactivated && !LoadFailed`) cuando el administrador (`SessionState.IsSystemAdmin`) tiene permiso **`Modify`** sobre `/admsec/role`.
- Diálogo modal flotante **`AdmRolePrivilegesModal`** con diseño maestro-detalle (dos paneles):
  - **Panel Izquierdo — Árbol Jerárquico de Privilegios:**
    - Se construye con **todos los privilegios activos (`status = 'A'`)** del sistema al que pertenece el rol editado (`EffectiveIdSystem`, que fuera de `MICROID` coincide 100% con el sistema donde inició sesión el usuario).
    - **Tratamiento de privilegios huérfanos:** Si un privilegio tiene un `id_parent > 0` cuyo padre no existe o está inactivo (no está en el conjunto de privilegios activos cargados), se ubica automáticamente como hijo de la **raíz**.
    - **Asociación mediante checkbox:** Todos los privilegios activos del sistema aparecen en el árbol; únicamente los asociados al rol tienen el checkbox marcado.
      - Al marcar un privilegio nuevo (no asociado previamente), se inicializa con **`Read = true`** y los otros 6 permisos (`Create`, `Modify`, `Delete`, `Validate`, `Execute`, `Approve`) en `false`.
      - La selección es **independiente por nodo**: marcar o desmarcar un nodo padre **NO** marca ni desmarca automáticamente a sus nodos hijos.
    - Filtro de búsqueda local en el árbol (por título, código o grupo) y controles para expandir/colapsar nodos.
    - **Reasignación de padre (`id_parent`) vía Drag & Drop:**
      - Habilitado en UI **únicamente** si el administrador posee **también** permiso **`Modify` sobre `/admsec/priv`**. Si no lo posee, los nodos no son arrastrables y no se muestra la zona de soltado a raíz.
      - Permite arrastrar un privilegio sobre otro privilegio para asignarlo como su hijo (`id_parent = target.IdPrivilege`), o arrastrarlo a la **zona explícita de Raíz** (`Soltar aquí para mover a la raíz`) para quitar su padre (`id_parent = 0`).
      - **Prevención de ciclos:** No se permite soltar un privilegio sobre sí mismo ni sobre ninguno de sus descendientes actuales (bloqueo visual en UI y validación estricta en BFF/Mock).
      - **Nota informativa de impacto global:** Cuando Drag & Drop está habilitado (y/o existen reasignaciones pendientes), se muestra una nota breve indicando que cambiar el padre de un privilegio actualiza su jerarquía en todo el sistema.
  - **Panel Derecho — Panel de Permisos Granulares (`PrivilegeAccess`):**
    - Al seleccionar (hacer clic sobre) un privilegio del árbol, muestra sus metadatos (`Title`, `Codename`, `GroupName`, `Action`, estado de asociación y padre actual) y los **7 interruptores/checkboxes de permisos granulares**:
      1. `Read` — Consultar
      2. `Create` — Crear
      3. `Modify` — Modificar
      4. `Delete` — Eliminar
      5. `Validate` — Validar
      6. `Execute` — Ejecutar
      7. `Approve` — Aprobar
    - Los controles de permisos granulares están habilitados cuando el privilegio seleccionado se encuentra **asociado** (checkbox marcado). Si el privilegio no está asociado, los 7 controles permanecen deshabilitados con una indicación clara para marcar primero el privilegio en el árbol.
  - **Pie de modal y guardado diferido:**
    - Resumen de cambios pendientes (ej. `+N a asociar / ~M permisos modificados / -K a desasociar / ↕R jerarquía`).
    - Botón **"Cancelar"** (y tecla `Esc`): descarta todos los cambios en memoria sin llamar al BFF.
    - Botón **"Aceptar cambios"**: habilitado únicamente cuando existen cambios pendientes; envía el delta consolidado al BFF (`PUT /api/roles/{id}/privileges`), muestra spinner durante el guardado, actualiza el estado y cierra notificando éxito al formulario padre.
- Soporte completo en ambos proveedores BFF: **`Api` (MicroID)** y **`Mock` (`IMockDataService`)**.

### 2.2 Fuera de Alcance
- Modificación de código fuente en `F:\LABORATORIO\2026\MICROID` (solo lectura).
- Asignación de privilegios durante la creación de un rol nuevo (`/admsec/role/create`).
- Consulta en modo solo lectura de `"Ver Roles"` o `"Ver Privilegios"` para usuarios sin permiso `Modify`/`Create`.
- Creación, edición o inactivación de roles o privilegios desde dentro de los modales (más allá del cambio de `id_parent` por Drag & Drop).
- Cambios en la lógica de login/autenticación o en el refresco de sesión de otros usuarios conectados.

---

## 3. Diseño de Interfaz y Experiencia de Usuario (UI/UX)

### 3.1 `AdmUserForm` y `AdmUserRolesModal`
- En `AdmUserForm.razor`, dentro de `.vogel-form-actions`:
  - Cuando coexistan botones secundarios (`Ver Sistemas` en `MICROID` y `Ver Roles` en todos los sistemas), agrupar los botones secundarios a la izquierda (`.vogel-form-actions__secondary`) y el botón primario (`Guardar Cambios` / `Crear Usuario`) a la derecha.
  - Botón `#btnViewUserRoles`: clase `vogel-btn-form-secondary`, ícono `icons/roles.svg`, texto `"Ver Roles"` (o `"Ver Roles (N)"` en modo creación cuando haya roles en borrador).
- `AdmUserRolesModal.razor` + `AdmUserRolesModal.razor.cs` + estilos en `AdmUserRolesModal.razor.css` (o reutilizando/extendiendo tokens visuales de `AdmUserSystemsModal`):
  - Encabezado con `icons/roles.svg`, título `"Roles del Usuario"`, subtítulo con `@Username` (o `"Nuevo usuario"` en creación) y botón cerrar (`×`).
  - Dos paneles con búsqueda independiente y selección múltiple con checkboxes:
    - Panel izquierdo: **Roles Asignados** (`Codename — Name`, badge opcional `Admin` si `IsAdmin == true`).
    - Franja central: botones solo-ícono `#btnAssociateRoles` (`icons/chevron-left.svg`, `title="Asignar (<)"`) y `#btnDisassociateRoles` (`icons/chevron-right.svg`, `title="Desasignar (>)"`).
    - Panel derecho: **Roles Disponibles** (`Codename — Name`).
  - Pie con resumen de cambios pendientes, botón **"Cancelar"** y botón **"Aceptar cambios"**.

### 3.2 `AdmRoleForm` y `AdmRolePrivilegesModal`
- En `AdmRoleForm.razor`, dentro de `.vogel-form-actions`:
  - Si `CanShowViewPrivilegesButton` es `true`, usar `.vogel-form-actions--split` colocando `#btnViewRolePrivileges` (`vogel-btn-form-secondary`, ícono `icons/privileges.svg`, texto `"Ver Privilegios"`) a la izquierda y `"Guardar Cambios"` a la derecha.
- `AdmRolePrivilegesModal.razor` + `AdmRolePrivilegesModal.razor.cs` + `AdmRolePrivilegesModal.razor.css` (y subcomponente recursivo `RolePrivilegeTreeNode.razor` + `.razor.cs` para renderizado limpio del árbol):
  - Encabezado con `icons/privileges.svg`, título `"Privilegios del Rol"`, subtítulo con `@RoleName (@RoleCodename)` y botón cerrar (`×`).
  - Nota informativa breve (solo cuando `CanReparent` es `true`): *"Arrastre un privilegio sobre otro para cambiar su padre, o hacia la raíz para dejarlo en nivel superior. Los cambios de jerarquía aplican a todo el sistema."*
  - Cuerpo dividido en dos columnas responsivas (`grid-template-columns: minmax(320px, 1.35fr) minmax(280px, 1fr)`):
    - **Columna Izquierda (Árbol de Privilegios):**
      - Barra superior con campo de búsqueda (`#txtFilterRolePrivileges`) y botones `"Expandir todo"` / `"Colapsar todo"`.
      - Zona de soltado de Raíz (`#dropZonePrivilegeRoot`, visible solo si `CanReparent == true`) con resaltado visual al arrastrar un nodo sobre ella.
      - Árbol recursivo (`role="tree"` / `role="treeitem"`): cada nodo muestra botón expandir/colapsar (si tiene hijos), indicador drag handle (si `CanReparent`), checkbox de asociación al rol, título (`Title`) y código (`Codename`), más badge sutil si tiene cambios pendientes.
      - Al arrastrar sobre un nodo destino válido, resalta el borde del destino; si el destino es inválido (el mismo nodo o un descendiente suyo), no permite el drop y muestra estado no permitido.
    - **Columna Derecha (Panel de Permisos Granulares):**
      - Si no hay nodo seleccionado: estado vacío instructivo (*"Seleccione un privilegio del árbol para configurar sus permisos granulares."*).
      - Si hay nodo seleccionado:
        - Cabecera con título, código, grupo, acción y padre actual (o `"Raíz"`).
        - Lista de los 7 permisos (`Consultar`, `Crear`, `Modificar`, `Eliminar`, `Validar`, `Ejecutar`, `Aprobar`) con switches/checkboxes accesibles y botón rápido `"Seleccionar todos"` / `"Limpiar todos"` (solo cuando el privilegio está asociado).
  - Pie con resumen de cambios pendientes, botón **"Cancelar"** y botón **"Aceptar cambios"**.

---

## 4. Contratos BFF Desacoplados ↔ MicroID y Mock

Todos los controladores en `Vogel.Server/Controllers/` permanecen 100% agnósticos a MicroID, delegando en `IUserAdminProviderService` e `IRoleAdminProviderService`. Cero URLs hardcodeadas.

### 4.1 Contratos Compartidos (`Vogel.Shared/DTOs/`)

#### En `UserAdminDtos.cs`:
- `UserRoleAssignmentItemDto`: `IdRole`, `IdSystem`, `Codename`, `Name`, `Description`, `IsAdmin`, `Status`.
- `UserRolesResponseDto`: `IdUser`, `IdSystem`, `Assigned: List<UserRoleAssignmentItemDto>`, `Available: List<UserRoleAssignmentItemDto>`.
- `SyncUserRolesRequestDto` (`IValidatableObject`, `MaxRolesPerSync = 200`):
  - `AssociateRoleIds: List<int>`
  - `DisassociateRoleIds: List<int>`
  - Valida IDs > 0, sin solapamiento entre listas, límite máximo por operación.
- `SyncUserRolesResponseDto`: `IdUser`, `IdSystem`, `Assigned`, `Available`, `AddedCount`, `RemovedCount`.

#### En `RoleAdminDtos.cs`:
- `PrivilegeAccessDto`: `Read`, `Create`, `Modify`, `Delete`, `Validate`, `Execute`, `Approve` (7 `bool`s).
- `RolePrivilegeNodeDto`: `IdPrivilege`, `IdSystem`, `IdParent` (`0` = raíz), `Codename`, `GroupName`, `Title`, `Action`, `Icon`, `Status`, `IsAssigned`, `Access: PrivilegeAccessDto`.
- `RolePrivilegesTreeResponseDto`: `IdRole`, `IdSystem`, `Items: List<RolePrivilegeNodeDto>`.
- `RolePrivilegeMutationItemDto`: `IdPrivilege`, `Access: PrivilegeAccessDto`.
- `PrivilegeReparentItemDto`: `IdPrivilege`, `NewIdParent` (`0` = raíz).
- `SyncRolePrivilegesRequestDto` (`IValidatableObject`, `MaxPrivilegesPerSync = 200`):
  - `AddPrivileges: List<RolePrivilegeMutationItemDto>`
  - `UpdatePrivileges: List<RolePrivilegeMutationItemDto>`
  - `RemovePrivilegeIds: List<int>`
  - `ReparentChanges: List<PrivilegeReparentItemDto>`
  - Valida IDs > 0, sin duplicados, sin solapamientos entre `Add`/`Update`/`Remove`, `NewIdParent >= 0`, `IdPrivilege != NewIdParent`, límites máximos.
- `SyncRolePrivilegesResponseDto`: `IdRole`, `IdSystem`, `Items: List<RolePrivilegeNodeDto>`, `AddedCount`, `UpdatedCount`, `RemovedCount`, `ReparentedCount`.

### 4.2 Endpoints BFF (`Vogel.Server/Controllers/`)

| Controlador | Endpoint BFF | Autorización BFF (Fail-Closed) | Rate Limit | Mapeo MicroID (`Api`) |
|---|---|---|---|---|
| `UsersController` | `GET /api/users/assignable-roles` | `IsSystemAdmin` + (`Create` **o** `Modify` en `/admsec/user`) | — | `POST /role/list` con `{ id_system: currentSystemId, filter: { status: "A" } }` |
| `UsersController` | `GET /api/users/{id:int}/roles` | `IsSystemAdmin` + `Modify` en `/admsec/user` | — | `POST /user/listrole` (`filter: { status: "A" }`) + `POST /user/oplistrole` |
| `UsersController` | `PUT /api/users/{id:int}/roles` | `IsSystemAdmin` + (`Modify` **o** `Create` en `/admsec/user`)* | `AdminMutation` | `POST /user/addrole` (si hay altas) + `POST /user/removerole` (si hay bajas) + reconsulta |
| `RolesController` | `GET /api/roles/{id:int}/privileges?idSystem=` | `AuthorizeAndResolveTargetSystemAsync` (`IsSystemAdmin`) + `Modify` en `/admsec/role` | — | `POST /role/listpriv` + `POST /role/oplistpriv` (sobre `id_system` del rol) |
| `RolesController` | `PUT /api/roles/{id:int}/privileges?idSystem=` | `AuthorizeAndResolveTargetSystemAsync` (`IsSystemAdmin`) + `Modify` en `/admsec/role` + **si `ReparentChanges.Count > 0`: exige `Modify` en `/admsec/priv`** | `AdminMutation` | 1) Validación de ciclos en el árbol resultante; 2) `POST /priv/update` por cada `ReparentChange`; 3) `POST /role/remove`; 4) `POST /role/add`; 5) `POST /role/updatepriv`; 6) reconsulta |

> \* **Nota de seguridad en `PUT /api/users/{id}/roles`:** Para soportar la asignación de roles inmediatamente después de crear un usuario cuando un administrador tiene `Create` pero no `Modify` sobre `/admsec/user`:
> - Si `DisassociateRoleIds` está vacío y solo hay `AssociateRoleIds`, se permite con `Create` o `Modify` sobre `/admsec/user` (o `Modify` para cualquier sincronización completa con desasociación). Si un perfil solo tiene `Read`, siempre recibe `403 Forbidden`.

### 4.3 Proveedor `Mock` (`MockUserAdminService`, `MockRoleAdminService`, `IMockDataService`)
- `IMockDataService` / `MockDataService`:
  - Exponer operaciones en memoria para consultar y sincronizar roles de usuario por `idSystem` (solo roles activos `Status == "A"`).
  - Exponer operaciones en memoria para consultar todos los privilegios activos de un sistema junto con sus asignaciones y matriz `PrivilegeAccessDto` por rol, sincronizar altas/actualizaciones/bajas de `role_privilege` y actualizar `IdParent` de privilegios validando existencia, estado activo, pertenencia al mismo `idSystem` y **cero ciclos circulares**.
- Mantener paridad total de códigos HTTP (`200`, `400`, `401`, `403`, `404`, `422`) y mensajes funcionales con el proveedor `Api`.

---

## 5. Requisitos de Seguridad de la Información (InfoSec)

1. **Autorización estricta en BFF (Fail-Closed):**
   - Ninguna verificación de visibilidad en UI reemplaza la autorización en el servidor.
   - `GET /api/users/{id}/roles` y `PUT /api/users/{id}/roles` exigen token válido + `IsSystemAdmin` + permiso granular en `/admsec/user` (nunca basta `Read`).
   - `GET /api/roles/{id}/privileges` y `PUT /api/roles/{id}/privileges` exigen token válido + `AuthorizeAndResolveTargetSystemAsync` (`IsSystemAdmin`, validando aislamiento multi-sistema para no-MICROID) + `Modify` en `/admsec/role`.
   - **Menor privilegio para Drag & Drop:** Si `PUT /api/roles/{id}/privileges` incluye al menos un elemento en `ReparentChanges`, el BFF exige **adicionalmente** permiso `Modify` sobre `/admsec/priv` (`403 Forbidden` si carece de él), bloqueando escalada de privilegios por manipulación directa de API.
2. **Restricción estricta en DOM:**
   - Los botones `"Ver Roles"` y `"Ver Privilegios"` y sus modales **no se renderizan en el DOM** si el usuario carece de los permisos requeridos.
   - Los atributos `draggable="true"` y la zona de soltado a raíz **no se renderizan/habilitan** si el usuario no tiene `Modify` sobre `/admsec/priv`.
3. **Validación de entrada y prevención de abuso:**
   - Validación de límites máximos (`MaxRolesPerSync = 200`, `MaxPrivilegesPerSync = 200`), IDs positivos, no duplicados, no solapamiento y prevención de ciclos jerárquicos en cliente y servidor.
   - `[EnableRateLimiting("AdminMutation")]` en todos los endpoints `PUT` de mutación.
   - Cero logging de tokens, encabezados `Authorization` o datos sensibles; errores de MicroID mapeados de forma sanitizada sin exponer stack traces.
4. **Auditoría obligatoria:** Revisión formal del agente `vogel-infosec-guardian` antes de pasar a QA End-to-End.

---

## 6. Criterios de Aceptación (`CA`)

| Código | Criterio de Aceptación |
|---|---|
| **CA-01** | En `AdmUserForm` (`/admsec/user/edit`), el botón `"Ver Roles"` es visible para usuarios administradores (`IsSystemAdmin`) en **todos los sistemas** únicamente cuando el usuario editado está activo y el administrador tiene permiso `Modify` sobre `/admsec/user`. No se renderiza en el DOM si solo tiene `Read`. |
| **CA-02** | En `AdmUserForm` (`/admsec/user/create`), el botón `"Ver Roles"` es visible para administradores (`IsSystemAdmin`) en todos los sistemas con permiso `Create` sobre `/admsec/user`. Al pulsar `"Aceptar cambios"` en el modal, los roles seleccionados quedan en borrador (con contador en el botón) y se asignan al BFF inmediatamente después de crear el usuario y obtener su `IdUser`. Si falla la asignación tras crear el usuario, se informa claramente sin perder el `IdUser` creado. |
| **CA-03** | El modal `AdmUserRolesModal` muestra exclusivamente **roles activos (`status = 'A'`)** del sistema de sesión en las listas `"Roles Asignados"` y `"Roles Disponibles"`, soporta búsqueda local, transferencia `<` / `>`, descarte al pulsar `"Cancelar"` / `Esc`, y persistencia en BFF únicamente al pulsar `"Aceptar cambios"`. |
| **CA-04** | En `AdmRoleForm` (`/admsec/role/edit`), el botón `"Ver Privilegios"` es visible únicamente en modo edición de un rol activo cuando el administrador tiene permiso `Modify` sobre `/admsec/role`. No se renderiza en creación ni para perfiles con solo `Read`. |
| **CA-05** | El modal `AdmRolePrivilegesModal` construye el árbol con **todos los privilegios activos** del sistema del rol (`EffectiveIdSystem`). Cualquier privilegio cuyo `id_parent` no esté activo/habilitado se ubica automáticamente como hijo de la raíz. Solo los privilegios asociados al rol aparecen con el checkbox marcado. |
| **CA-06** | Marcar un privilegio no asociado en el árbol lo asocia en memoria con `Read = true` y los otros 6 permisos en `false`. Marcar o desmarcar un nodo padre **no** altera en cascada la selección ni los permisos de sus nodos hijos. |
| **CA-07** | Al seleccionar un privilegio en el árbol, el panel derecho muestra los 7 permisos granulares (`Read`, `Create`, `Modify`, `Delete`, `Validate`, `Execute`, `Approve`) reflejando su estado actual y permitiendo activarlos/desactivarlos cuando el privilegio está asociado. |
| **CA-08** | Cuando el administrador posee también `Modify` sobre `/admsec/priv`, puede arrastrar y soltar (Drag & Drop) un privilegio sobre otro para cambiar su padre, o sobre la zona de raíz para quitar el padre (`id_parent = 0`), impidiendo ciclos (sobre sí mismo o descendientes). Si NO posee `Modify` sobre `/admsec/priv`, el Drag & Drop queda deshabilitado en UI y rechazado con `403` en BFF. |
| **CA-09** | En `AdmRolePrivilegesModal`, ningún cambio (asociación, desasociación, permisos granulares ni cambios de padre) se envía al Backend hasta pulsar `"Aceptar cambios"`. Al cancelar o pulsar `Esc`, todo se descarta. Al aceptar, el BFF persiste todos los cambios correctamente tanto en modo `Api` (MicroID) como en modo `Mock`. |
| **CA-10** | Los controladores `UsersController` y `RolesController` permanecen desacoplados (sin referencias a MicroID), aplican autorización fail-closed, rate limiting `AdminMutation` y pasan la auditoría de `vogel-infosec-guardian` sin hallazgos críticos/altos. |
| **CA-11** | Toda la suite automatizada (`Vogel.Tests`: unitarias de Backend/Mock/Api, bUnit de Frontend y pruebas de autorización) compila y pasa en verde, y `vogel-qa-verifier` certifica los flujos End-to-End. |
