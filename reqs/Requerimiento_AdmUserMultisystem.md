# Requerimiento: Administración de Usuarios Multi-Sistema (`AdmUser`)

- **Módulo:** Administración de Seguridad — Usuarios (`AdmUser`, ruta `/admsec/user`)
- **Rama de trabajo:** `adm-user-multisystem-ux` (creada desde `main`)
- **Fecha:** 2026-12-04
- **Estado:** En revisión del usuario (pendiente de aprobación antes de implementación)

---

## 1. Propósito

Adaptar el módulo de **Administración de Usuarios (`AdmUser`)** al modelo multi-sistema real de identidad, donde un mismo usuario (`app_user`) puede pertenecer simultáneamente a múltiples sistemas (`user_system`). El rediseño elimina la selección manual de sistema en las vistas generales de usuarios, incorpora escritura predictiva en `txtUsername` para reutilizar o reactivar usuarios globales existentes al crear/matricular en el sistema actual, protege la integridad multi-sistema al eliminar (desasociando únicamente `user_system`) y añade un diálogo flotante **"Ver Sistemas"** exclusivo para `SystemId = "MICROID"` que permite consultar/administrar las asociaciones de un usuario con los sistemas activos.

---

## 2. Alcance

### 2.1 Incluido
1. **Eliminación del selector/campo de sistema en `AdmUser`:**
   - Eliminar el `<select>` de sistema en `AdmUserFilter` (`#adm-user-filter-system`) y el campo/selector de sistema en `AdmUserForm` (`#selUserSystem` / `#txtUserSystem`).
   - Todas las operaciones del módulo en `AdmUser` operan sobre el sistema donde el usuario inició sesión (resuelto exclusivamente desde la configuración del BFF: `MicroId:SystemNumericId` / `MicroId:SystemId`).
   - Se mantiene el filtro de **Estado** (`Activos`, `Inactivos`, `Todos`) en `AdmUserFilter` y el botón **Reactivar** en `AdmUserList` (decisión funcional: Opción A).
2. **Escritura predictiva en `txtUsername` (modo creación `/admsec/user/create`):**
   - Al digitar en `txtUsername`, se consulta al BFF (`GET /api/users/search?term=...`) con *debounce* y se despliega un listado flotante con **máximo 5 coincidencias** de usuarios existentes a nivel global (activos `'A'` e inactivos `'I'`, sin filtrar por sistema).
   - Los usuarios inactivos (`status = 'I'`) se renderizan visualmente en el listado predictivo con **fuente en rojo**.
   - Al seleccionar un usuario existente del listado predictivo:
     - El formulario pasa a comportarse como **edición/matrícula** de ese usuario existente (precargando sus datos demográficos y de autenticación, bloqueando `txtUsername` y ocultando el campo de contraseña inicial; permitiendo limpiar/resetear si se desea volver a crear un usuario nuevo).
     - Al pulsar **Guardar**:
       - Si el usuario seleccionado está **activo (`'A'`)**: se actualizan sus datos (si procede) y se asocia al sistema actual (`POST /user/update` + `POST /sysusr/create`).
       - Si el usuario seleccionado está **inactivo (`'I'`)**: antes de persistir, se muestra una **advertencia de confirmación en pantalla** con el texto exacto:
         > **"Este usuario estaba desactivado previamente, por favor confirmar que desea activarlo"**
       - Solo tras la confirmación explícita del administrador se ejecuta el flujo ordenado: `POST /user/reactivate` → `POST /user/update` → `POST /sysusr/create`.
3. **Eliminación lógica segura multi-sistema (`DELETE /api/users/{id}`):**
   - Al eliminar un usuario desde `AdmUserForm`, el BFF **únicamente desasocia** al usuario del sistema actual eliminando su relación en `user_system` (`POST /sysusr/delete`, que traslada el vínculo a `user_system_hst` y los roles de ese sistema a `user_role_hst`), **sin** inactivar la cuenta global en `app_user` ni en el IdP (para no inhabilitarlo en otros sistemas).
   - Se conserva la protección anti-auto-eliminación (el administrador autenticado no puede desasociarse a sí mismo del sistema actual) y la eliminación de la caché obsoleta `DeactivatedSystemUsersCache`.
   - Actualizar textos de confirmación y etiqueta de la sección de peligro en `AdmUserForm` para reflejar con claridad que se trata de **desasociar al usuario del sistema actual** (no inactivarlo globalmente).
4. **Diálogo flotante `"Ver Sistemas"` y comportamiento extendido exclusivo cuando `SystemId == "MICROID"`:**
   - Visible únicamente cuando el sistema configurado es `"MICROID"` y el usuario autenticado es administrador de `MICROID` (`SessionState.IsMicroIdSystemAdmin`, con doble barrera en BFF y exclusión estricta `@if` en DOM).
   - **Listado global de usuarios en `AdmUserList` (`GET /api/users`):**
     - Cuando `SystemId == "MICROID"` y el operador es administrador de `MICROID`, el listado principal muestra **todos los usuarios del sistema global (`app_user`)** (no únicamente los vinculados a `MICROID`), invocando `POST /user/list` con `id_system: null` (en modo `Mock`, devolviendo todos los usuarios globales sin filtrar por el vínculo `MICROID`).
     - Asimismo, la consulta de detalle (`GET /api/users/{id}`) y actualización (`PUT /api/users/{id}`) en `MICROID` permiten operar sobre cualquier usuario global aunque no esté asociado a `MICROID`.
     - En sistemas satélite (`SystemId != "MICROID"`), se mantiene el aislamiento estricto mostrando y operando únicamente sobre los usuarios vinculados a ese sistema (`id_system = _options.SystemNumericId`).
   - **Botón `"Ver Sistemas"` habilitado también en Creación (`IdUser == 0`) y sin asociación por defecto a `MICROID`:**
     - Ubicado al final de `AdmUserForm`, en la misma barra de acciones del botón de guardar, **alineado a la izquierda**, disponible tanto en **Creación** (`IdUser == 0`) como en **Edición / Matrícula** (`IdUser > 0`) cuando `SystemId == "MICROID"` y `SessionState.IsMicroIdSystemAdmin`.
     - **En Creación (`IdUser == 0`):**
       - Al crear un usuario desde `MICROID`, **NO se asigna automáticamente a `MICROID` por defecto**.
       - Al abrir `"Ver Sistemas"` antes de guardar, el panel izquierdo (`Sistemas Asociados`) inicia vacío (o con los sistemas preseleccionados en el formulario) y el panel derecho (`Sistemas Disponibles`) se carga con todos los sistemas soportados activos (`GET /api/systems?status=A`).
       - Al pulsar `"Aceptar cambios"` en el diálogo durante creación, los sistemas seleccionados se conservan localmente en el formulario (sin persistir todavía) y al pulsar **Guardar** se envían en `CreateUserRequestDto.SystemIds`, de modo que el BFF crea el usuario (`POST /user/create`) y asocia únicamente los sistemas seleccionados mediante `POST /sysusr/create` (si no se seleccionó ninguno, el usuario se crea sin vínculo a `MICROID`).
       - En sistemas satélite (`SystemId != "MICROID"`), el botón `"Ver Sistemas"` no existe en el DOM, el BFF ignora `SystemIds` y asocia automáticamente al sistema donde inició sesión el operador.
     - **En Edición / Matrícula (`IdUser > 0`):**
       - Al hacer clic abre el **diálogo flotante modal** (`AdmUserSystemsModal.razor` + `.razor.cs`) consultando `GET /api/users/{id}/systems` (`POST /sysusr/listsys` + `POST /sysusr/oplistsys`):
         - **Panel izquierdo:** encabezado `<h3>Sistemas Asociados</h3>`, campo de texto de filtro local y listado multiselección con checkbox a la izquierda de cada sistema asociado al usuario.
         - **Franja central:** 2 botones solo con ícono SVG (`wwwroot/icons/chevron-left.svg` y `wwwroot/icons/chevron-right.svg`) y texto únicamente en `title`/`aria-label` (tooltip): `"Asociar (<)"` y `"Desasociar (>)"`.
         - **Panel derecho:** encabezado `<h3>Sistemas Disponibles</h3>`, campo de texto de filtro local y listado multiselección con checkbox a la izquierda de los sistemas **activos** que aún no están asociados al usuario.
         - **Acción de guardado diferido:** mover elementos con `<` y `>` actualiza únicamente el estado local del diálogo; los cambios reales (`POST /sysusr/create` y `POST /sysusr/delete`) **solo se aplican** cuando el usuario hace clic en el botón inferior **`"Aceptar cambios"`**.
         - **Modo solo lectura:** si el administrador solo tiene permiso `Read` (sin `Modify`) sobre `/admsec/user`, el diálogo permite consultar ambos listados y filtrar, pero oculta/deshabilita los botones `<`, `>` y `"Aceptar cambios"`.

### 2.2 Fuera de alcance
- Modificación directa del repositorio `F:\LABORATORIO\2026\MICROID` (en modo estricto solo lectura desde Vogel; el ajuste acordado `id_system = null` en `POST /user/list` se documenta como contrato exacto de integración en la sección 4.2).
- Inactivación global definitiva de `app_user` (`/user/delete`) desde `AdmUser`.
- Gestión de roles por usuario (`AdmRelations` / `user/addrole`) o cambio de contraseña (`user/changepw`).

---

## 3. Diseño de Interfaz de Usuario (UI / UX)

### 3.1 `AdmUserFilter.razor` y `AdmUserList.razor`
- Se remueve el bloque `<select id="adm-user-filter-system">` de `AdmUserFilter.razor` y las propiedades/métodos de selección de sistema asociados (`CanSelectSystem`, `SelectedSystemValue`, `HandleSystemChangedAsync`).
- Se conservan los filtros **Estado** (`Activos`, `Inactivos`, `Todos`), **Autenticación** (`Todos`, `Interna`, `Directorio Activo`, `Proveedor Externo`) y **Búsqueda** libre.
- Se conserva el botón **Reactivar** en `AdmUserList.razor` para registros con `Status != "A"`.

### 3.2 `AdmUserForm.razor` (Crear / Editar / Matricular usuario existente)
- **Eliminación de campo Sistema:** se retira el control `Sistema` (`#selUserSystem` / `#txtUserSystem`). La fila superior muestra `Estado` (y `ID Usuario` cuando `IdUser > 0`).
- **Escritura predictiva en `txtUsername` (solo en creación antes de fijar un usuario existente):**
  - Input `#txtUsername` con `@oninput` (debounce ~250 ms, mínimo 1 carácter no vacío).
  - Desplegable `role="listbox"` posicionado bajo `#txtUsername` mostrando hasta **5 coincidencias** (`username`, nombre completo / correo y badge/estilo de estado).
  - Los elementos con `Status == "I"` aplican clase CSS dedicada (p. ej. `.adm-user-predict-item--inactive`) con **color de fuente rojo** (`#dc2626` / variable semántica de error).
  - Al seleccionar un usuario existente:
    - Se marca `IsExistingUserSelected = true`, se fija `IdUser`, `SelectedExistingStatus = item.Status`, se cargan sus datos en el formulario, se bloquea `#txtUsername` (con botón discreto "Cambiar usuario" para limpiar la selección si el admin se equivocó) y se oculta el campo `Contraseña Inicial`.
    - El botón de guardar cambia a `"Asociar y Guardar"` (o `"Guardar Cambios"`).
  - **Confirmación de reactivación (usuario inactivo seleccionado):**
    - Al pulsar Guardar sobre un usuario con `SelectedExistingStatus == "I"`, no se envía todavía la petición; se muestra un bloque de advertencia `role="alertdialog"` en pantalla con el mensaje exacto:
      > `"Este usuario estaba desactivado previamente, por favor confirmar que desea activarlo"`
    - Botones: `"Confirmar y activar"` y `"Cancelar"`.
- **Sección 3 — Desasociación del sistema actual (`CanShowDeactivateSection`):**
  - Título y descripción actualizados para indicar que la acción **desasocia al usuario del sistema actual** y revoca únicamente sus roles en este sistema, sin desactivar su cuenta en otros sistemas.
  - Mantiene el campo opcional de motivo (`#txtUserDelDescription`, máx. 500 chars) y doble confirmación en pantalla.
- **Barra de botones inferior (`.vogel-form-actions`):**
  - Distribución `display: flex; justify-content: space-between; align-items: center;`.
  - **Izquierda:** botón `"Ver Sistemas"` (`#btnViewUserSystems`) renderizado exclusivamente bajo `@if (CanShowViewSystemsButton)` (`SessionState.IsMicroIdSystemAdmin && IdUser > 0 && !LoadFailed && !IsDeactivated`), con ícono `icons/systems.svg`.
  - **Derecha:** botón de guardar (`SubmitButtonText`), visible bajo `@if (CanSubmitForm)`.

### 3.3 Diálogo flotante `AdmUserSystemsModal.razor` + `.razor.cs`
- Overlay modal (`role="dialog"`, `aria-modal="true"`, cierre con tecla `Escape` o botón cerrar/cancelar).
- Cuerpo en grid de 3 columnas (`1fr auto 1fr`, responsivo en móvil):
  - **Columna izquierda:** `<h3>Sistemas Asociados</h3>`, input filtro `#txtFilterAssociatedSystems`, lista desplazable de checkboxes (checkbox a la izquierda + `Alias — Name`).
  - **Columna central:** 2 botones cuadrados solo con ícono SVG y `title` + `aria-label`:
    - Botón asociar: ícono `icons/chevron-left.svg`, tooltip `"Asociar (<)"`, mueve los sistemas marcados en "Sistemas Disponibles" hacia "Sistemas Asociados".
    - Botón desasociar: ícono `icons/chevron-right.svg`, tooltip `"Desasociar (>)"`, mueve los sistemas marcados en "Sistemas Asociados" hacia "Sistemas Disponibles".
  - **Columna derecha:** `<h3>Sistemas Disponibles</h3>`, input filtro `#txtFilterAvailableSystems`, lista desplazable de checkboxes (checkbox a la izquierda + `Alias — Name`).
- **Pie del diálogo:** indicador de cambios pendientes (`+N a asociar / -M a desasociar`), botón `"Cancelar"` y botón primario **`"Aceptar cambios"`** (deshabilitado si no hay cambios pendientes o durante el guardado; oculto en modo solo lectura).

---

## 4. Contratos BFF (`Vogel.Server`) y MicroID

### 4.1 Endpoints del BFF (`UsersController` — `/api/users` y `/api/v1/users`)

| Operación | Método y Ruta BFF | Privilegio RBAC (`/admsec/user`) | Guard adicional | Descripción |
|---|---|---|---|---|
| Listar usuarios del sistema actual | `GET /api/users?status=&sysauth=&search=` | `Read` | `IsSystemAdmin` | Lista usuarios del sistema de sesión (`_options.SystemNumericId`); se ignora/retira selección arbitraria de `idSystem`. |
| Búsqueda predictiva global | `GET /api/users/search?term=...` | `Create` | `IsSystemAdmin` | Devuelve hasta 5 coincidencias globales (activos `'A'` e inactivos `'I'`) para autocompletado de `txtUsername`. |
| Obtener usuario por ID | `GET /api/users/{id:int}` | `Read` | `IsSystemAdmin` + ownership `user_system` | Detalle del usuario vinculado al sistema actual. |
| Crear usuario nuevo | `POST /api/users` | `Create` | `IsSystemAdmin` + `AdminMutation` | Crea en `app_user` + IdP y asocia al sistema actual. |
| Asociar/actualizar usuario existente al sistema actual | `POST /api/users/{id:int}/enroll` | `Create` | `IsSystemAdmin` + `AdminMutation` | Para usuario seleccionado en `txtUsername`: opcionalmente reactiva (si `confirmReactivate == true` y estaba `'I'`), actualiza datos y asocia al sistema actual (`sysusr/create`). |
| Actualizar usuario | `PUT /api/users/{id:int}` | `Modify` | `IsSystemAdmin` + `AdminMutation` + ownership | Actualiza datos demográficos/auth del usuario en el sistema actual. |
| Desasociar usuario del sistema actual | `DELETE /api/users/{id:int}` | `Delete` | `IsSystemAdmin` + `AdminMutation` + ownership + anti-self | Elimina únicamente la relación `user_system` del sistema actual (`POST /sysusr/delete`), sin inactivar `app_user`. |
| Reactivar usuario | `POST /api/users/{id:int}/reactivate` | `Create` | `IsSystemAdmin` + `AdminMutation` | Mantenido por compatibilidad con botón Reactivar en lista (Opción A). |
| Consultar sistemas del usuario (`Ver Sistemas`) | `GET /api/users/{id:int}/systems` | `Read` | **`IsMicroIdSystemAdmin` + `SystemId == "MICROID"`** | Devuelve `{ associated: [...], available: [...] }` combinando `sysusr/listsys` y `sysusr/oplistsys`. |
| Sincronizar sistemas del usuario (`Aceptar cambios`) | `PUT /api/users/{id:int}/systems` | `Modify` | **`IsMicroIdSystemAdmin` + `SystemId == "MICROID"`** + `AdminMutation` + anti-self-lockout | Recibe `{ associateSystemIds: [...], disassociateSystemIds: [...] }` y aplica `sysusr/create` / `sysusr/delete`. |

### 4.2 Contratos hacia MicroID (`MicroIdUserAdminService`, modo `AuthProvider = "Api"`)

1. **Búsqueda predictiva global (`GET /api/users/search?term=...`):**
   - Invoca **`POST /user/list`** con:
     ```json
     {
       "data": {
         "id_system": null,
         "filter": {
           "status": null,
           "sysauth": null,
           "search": "<term>"
         }
       }
     }
     ```
   - **Prerrequisito acordado en `MICROID`:** `UserService.ListUsersBySystemAsync` debe aceptar `id_system = null` para consultar directamente `app_user` (sin `JOIN user_system`), incluyendo registros con `status = 'A'` e `'I'`.
   - El BFF filtra priorizando coincidencias de `username` (contiene/empieza por `term`, *case-insensitive*) y trunca el resultado a **máximo 5 elementos** antes de devolverlo al cliente.
2. **Asociación de usuario existente (`POST /api/users/{id}/enroll`):**
   - Si el usuario está inactivo (`status == 'I'`):
     - Si `confirmReactivate != true`, el BFF responde `409 Conflict` / `422 Unprocessable Entity` indicando que se requiere confirmación de reactivación (defensa en profundidad).
     - Si `confirmReactivate == true`: ejecuta secuencialmente:
       1. `POST /user/reactivate` (`{ id_user }`)
       2. `POST /user/update` (`{ id_user, email, first_name, last_name, alias, mfa, sysauth, avatar }`)
       3. `POST /sysusr/create` (`{ id_system: _options.SystemNumericId, id_user }`)
   - Si el usuario ya está activo (`status == 'A'`):
     1. `POST /user/update`
     2. `POST /sysusr/create` (`{ id_system: _options.SystemNumericId, id_user }`) — idempotente si ya estaba vinculado.
3. **Desasociación (`DELETE /api/users/{id}`):**
   - Verifica ownership (`POST /sysusr/get`) y anti-auto-eliminación (el `username` del usuario objetivo no puede coincidir con el `username` del JWT autenticado).
   - Invoca **`POST /sysusr/delete`** con `{ id_system: _options.SystemNumericId, id_user: id, del_description }`.
   - **No** invoca `POST /user/delete`.
4. **Sistemas del usuario (`GET / PUT /api/users/{id}/systems`):**
   - Consulta paralela a `POST /sysusr/listsys` (`{ id_user, filter: { status: "A" } }`) y `POST /sysusr/oplistsys` (`{ id_user }`).
   - En sincronización (`PUT`), ejecuta `POST /sysusr/create` para cada ID en `associateSystemIds` y `POST /sysusr/delete` para cada ID en `disassociateSystemIds` (validando anti-auto-desasociación del sistema `MICROID` si el usuario editado es el mismo operador autenticado).

### 4.3 Proveedor `Mock` (`MockUserAdminService`, modo `AuthProvider = "Mock"`)
- Implementa la totalidad de `IUserAdminProviderService` (incluyendo `SearchUsersAsync`, `EnrollExistingUserAsync`, `DeactivateUserAsync` como desasociación en `_userSystemLinks`, `GetUserSystemsAsync` y `SyncUserSystemsAsync`) usando `IMockDataService` y catálogo en memoria de sistemas activos para pruebas locales 100% funcionales sin depender de MicroID.
- Incluye al menos un usuario inactivo (`status = "I"`) y usuarios en sistemas alternativos en los datos semilla del proveedor `Mock` para facilitar QA E2E del autocompletado predictivo y reactivación.

---

## 5. Requisitos de Seguridad de la Información (InfoSec)

1. **Control de Acceso (OWASP A01 / RBAC granular):**
   - Todos los endpoints nuevos y modificados en `UsersController` validan sesión + `IsSystemAdmin` + privilegio granular `/admsec/user` (`Read`, `Create`, `Modify`, `Delete`).
   - Los endpoints `GET /api/users/{id}/systems` y `PUT /api/users/{id}/systems` aplican **doble barrera *fail-closed***: solo se permiten cuando la configuración del BFF tiene `SystemId == "MICROID"` **y** el usuario autenticado posee rol administrador de `MICROID` (`IsMicroIdSystemAdmin`). Cualquier invocación desde otro sistema o rol no autorizado responde `403 Forbidden`.
   - En `Vogel.Client`, el botón `"Ver Sistemas"` y el modal `AdmUserSystemsModal` se excluyen estrictamente del DOM mediante `@if` cuando no se cumplen las condiciones de seguridad.
2. **Anti-BOLA / Anti-IDOR y aislamiento multi-sistema:**
   - Al eliminar el parámetro `idSystem` seleccionable desde la UI, el BFF resuelve siempre el sistema objetivo desde su propia configuración (`_options.SystemNumericId`), impidiendo que un cliente manipule un `idSystem` arbitrario en `GET/POST/PUT/DELETE /api/users`.
   - `GET /api/users/search` devuelve únicamente campos mínimos necesarios para el autocompletado y precarga (nunca contraseñas, hashes, tokens ni secretos) y limita estrictamente la respuesta a **5 registros** y tasa protegida para mitigar enumeración masiva.
3. **Protección contra auto-bloqueo (Anti-Self-Lockout):**
   - `DELETE /api/users/{id}` bloquea con `422` si el usuario a desasociar coincide con el usuario autenticado en el JWT.
   - `PUT /api/users/{id}/systems` bloquea con `422` si el administrador autenticado intenta desasociarse a sí mismo del sistema actual (`MICROID`).
4. **Manejo seguro de errores (CWE-209) y cero secretos en logs:**
   - Mensajes de error amigables en español sin exponer nombres internos (`MicroID`, `Keycloak`, tablas SQL como `user_system` o `app_user`, ni *stack traces*) en la UI.
   - Cero URLs hardcodeadas en código fuente; cero contraseñas en logs.
5. **Revisión obligatoria:** Auditoría formal de `vogel-infosec-guardian` antes de QA y PR.

---

## 6. Criterios de Aceptación

- **CA-01 (Sin selector ni campo de sistema):** En `AdmUserFilter` y `AdmUserForm` (crear y editar) no existe ningún `<select>` ni `<input>` de sistema; todas las operaciones actúan sobre el sistema donde inició sesión el usuario.
- **CA-02 (Autocompletado predictivo en `txtUsername`):** Al digitar en `txtUsername` en `/admsec/user/create`, se muestra un desplegable con máximo 5 coincidencias globales (activos e inactivos); los usuarios inactivos se visualizan con fuente en color rojo.
- **CA-03 (Selección y asociación de usuario activo existente):** Al seleccionar un usuario activo del listado predictivo, el formulario precarga sus datos comportándose como edición (sin solicitar contraseña) y al guardar lo actualiza y asocia al sistema actual (`POST /sysusr/create`).
- **CA-04 (Advertencia y reactivación de usuario inactivo existente):** Al seleccionar un usuario inactivo del listado predictivo y pulsar Guardar, se exhibe la advertencia `"Este usuario estaba desactivado previamente, por favor confirmar que desea activarlo"`. Al cancelar no se realiza ningún cambio; al confirmar se reactiva (`/user/reactivate`), actualiza (`/user/update`) y asocia al sistema actual (`/sysusr/create`).
- **CA-05 (Eliminación lógica solo desasocia `user_system`):** Al confirmar la eliminación de un usuario desde `AdmUserForm`, el BFF invoca únicamente `POST /sysusr/delete` (desasociación del sistema actual), manteniendo al usuario activo en `app_user` y en sus demás sistemas. Se bloquea la auto-desasociación del administrador autenticado (`422`).
- **CA-06 (Filtro Estado y botón Reactivar conservados):** `AdmUserFilter` conserva el filtro de Estado (`Activos` / `Inactivos` / `Todos`) y `AdmUserList` conserva el botón `Reactivar` para registros inactivos.
- **CA-07 (Botón y diálogo flotante `"Ver Sistemas"` exclusivo de `MICROID`):**
  - Cuando `SystemId == "MICROID"` y el usuario es administrador de `MICROID`, `AdmUserForm` muestra el botón `"Ver Sistemas"` en la barra inferior alineado a la izquierda. Cuando `SystemId != "MICROID"`, el botón y diálogo no existen en el DOM y los endpoints `/api/users/{id}/systems` responden `403`.
  - El diálogo muestra `<h3>Sistemas Asociados</h3>` (izquierda) y `<h3>Sistemas Disponibles</h3>` (derecha), cada uno con filtro de texto y lista multiselección con checkbox a la izquierda, separados por 2 botones solo-ícono con tooltips `"Asociar (<)"` y `"Desasociar (>)"`.
  - Los cambios solo se persisten en el backend al hacer clic en `"Aceptar cambios"`; cerrar/cancelar descarta los movimientos pendientes.
- **CA-08 (Calidad, Seguridad y QA):** Compilación limpia (`dotnet build`), suite de pruebas unitarias verde (`dotnet test`), dictamen `APROBADO` de `vogel-infosec-guardian` y verificación E2E aprobada por `vogel-qa-verifier` (incluyendo modo `Mock` y validación de contratos `Api`).
- **CA-09 (Botón `"Ver Sistemas"` en Creación sin asignación por defecto a `MICROID`):** Cuando `SystemId == "MICROID"` y el usuario es administrador de `MICROID`, al crear un usuario nuevo (`IdUser == 0`) el botón `"Ver Sistemas"` está habilitado en la barra inferior izquierda, abre el diálogo con `Sistemas Asociados` vacío y `Sistemas Disponibles` con todos los sistemas activos, conserva la selección local al pulsar `"Aceptar cambios"`, y al guardar el usuario (`POST /api/users`) solo lo asocia a los sistemas seleccionados (sin asociarlo a `MICROID` por defecto). Fuera de `MICROID`, `SystemIds` es ignorado por el BFF y el usuario se asocia automáticamente al sistema de sesión.
- **CA-10 (Listado global de usuarios en `MICROID`):** Cuando `SystemId == "MICROID"` y el usuario es administrador de `MICROID`, `GET /api/users` y `AdmUserList` muestran todos los usuarios globales (no únicamente los vinculados a `MICROID`), permitiendo consultar y editar cualquier usuario global. En sistemas satélite (`SystemId != "MICROID"`), el listado continúa restringido únicamente a los usuarios asociados al sistema de sesión.
