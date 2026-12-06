# Requerimiento: Reorganización de Secciones y Aislamiento de Scroll en `WorkViewFrame`

## 1. Propósito
Alinear todas las vistas de trabajo basadas en el componente marco `WorkViewFrame` con la especificación del Requerimiento Maestro (Sección 2.3.9) y corregir el comportamiento de espaciado y desplazamiento vertical:
1. Establecer el orden estricto de secciones dentro del cuerpo de `WorkViewFrame`:
   - **`InfoFrame`**
   - **`CaptureFrame`**
   - **`FilterFrame`**
   - **`ListFrame`**
2. Eliminar el espacio innecesario existente entre el encabezado de trabajo (`.vogel-header-work`) y el contenedor principal (`.vogel-work-view-frame__container`), el cual además provocaba un desplazamiento global al iniciar el scroll.
3. Fijar el layout de `WorkViewFrame` al alto disponible del viewport para que la página no se desplace globalmente y, al hacer scroll, **únicamente se desplacen los registros dentro de `ListFrame`**, manteniendo siempre visibles los encabezados/títulos de columnas (`<thead>` en `ListViewFrame` y cabeceras de panel en vistas tipo árbol como `AdmPrivList`), las secciones superiores (`HeaderWork`, `InfoFrame`, `CaptureFrame`, `FilterFrame`) y la barra de paginación.

---

## 2. Diagnóstico Técnico del Estado Actual

1. **Orden invertido de secciones en `WorkViewFrame.razor`:**
   - Actualmente `Vogel.Client/Components/Frames/WorkViewFrame.razor` renderiza `FilterFrame` **dentro** de `.vogel-work-master-sticky` y **antes** de `CaptureFrame` (`InfoFrame` → `FilterFrame` → `CaptureFrame` → `ListFrame`), contradiciendo el orden requerido (`InfoFrame` → `CaptureFrame` → `FilterFrame` → `ListFrame`) y anidando indebidamente el panel de filtros dentro de la tarjeta maestra.
2. **Origen del espacio innecesario y del desplazamiento al hacer scroll:**
   - En `Vogel.Client/wwwroot/css/app.css`, `.vogel-work-view-frame__body` define `padding: 2rem 2.5rem;`, generando **32px (`2rem`)** de separación vertical vacía entre `<header class="vogel-header-work">` y `<div class="vogel-work-view-frame__container">` (además de `padding: 1rem` en `.vogel-page-content` en resoluciones `<= 640px`).
   - Como `.vogel-work-view-frame` usa `min-height: calc(100vh - var(--header-height) - var(--footer-height))` sin acotar `height`/`overflow`, el scroll ocurre sobre `window`/`document`: al desplazarse verticalmente, todo el contenedor sube primero esos `2rem` hasta topar con `position: sticky` de `.vogel-work-master-sticky`, desplazando la vista y ocultando `CaptureFrame` y los títulos de `ListFrame`.
3. **Ausencia de scroll aislado en registros y encabezados fijos en `ListViewFrame` / `AdmPrivList`:**
   - En `app.css`, `.vogel-list-view-frame__table-wrapper` solo define `overflow-x: auto` (sin `overflow-y: auto` ni `flex: 1; min-height: 0`), y `.vogel-table__head` / `.vogel-table th` no tienen `position: sticky; top: 0`.
   - En `AdmPrivList.razor.css`, `.adm-priv-tree-grid` fija `min-height: 380px` y `.adm-priv-tree-wrap` fija `max-height: 460px` en lugar de adaptarse flexiblemente (`flex: 1; min-height: 0`) al espacio restante de `ListFrame`.

---

## 3. Alcance

### Incluido
- **Componente Marco `WorkViewFrame` (`Vogel.Client/Components/Frames/WorkViewFrame.razor` y `.razor.cs`):**
  - Reordenar las secciones del cuerpo para renderizar estrictamente:
    1. `InfoFrame` (junto con alerta de acción `_actionMessage` y barra `ActionSet` cuando `ShowActionToolbar` aplique; omitiendo el contenedor maestro si no hay contenido que mostrar).
    2. `CaptureFrame` (`.vogel-work-section--capture`).
    3. `FilterFrame` (`.vogel-work-section--filter`, extraído fuera del contenedor maestro de `InfoFrame`).
    4. `ListFrame` (`.vogel-work-section--list`).
    5. `ChildContent` opcional (`.vogel-work-section--content`), si se suministra.
- **Componente `ListViewFrame` (`Vogel.Client/Components/Frames/ListViewFrame.razor`):**
  - Garantizar que el overlay de carga (`.vogel-list-view-frame__overlay`) cubra de forma consistente el área visible de la lista y que únicamente el contenedor `.vogel-list-view-frame__table-wrapper` desplace verticalmente las filas (`<tbody>`), manteniendo fijos `<thead class="vogel-table__head">` (`<th>` con `position: sticky; top: 0`) y la barra inferior `.vogel-pagination`.
- **Sistema de Estilos Globales y de Vistas de Lista (`Vogel.Client/wwwroot/css/app.css`, `AdmPrivList.razor.css`, `OpSecundariaListFrame`):**
  - Eliminar el `padding-top` de `.vogel-work-view-frame__body` (`padding-top: 0`) y cualquier padding superior heredado en `.vogel-page-content` cuando aloja `.vogel-work-view-frame`, suprimiendo por completo el espacio entre `.vogel-header-work` y `.vogel-work-view-frame__container`.
  - Acotar `.vogel-work-view-frame` al alto exacto disponible entre el header global y el footer (`height: calc(100vh - var(--header-height) - var(--footer-height))` con soporte `100dvh` y `overflow: hidden`), con `flex-shrink: 0` en `HeaderWork`, `InfoFrame`, `CaptureFrame`, `FilterFrame` y `FooterFrame`, y `flex: 1 1 auto; min-height: 0; overflow: hidden` en `.vogel-work-view-frame__body`, `.vogel-work-view-frame__container` y `.vogel-work-section--list`.
  - Colapsar automáticamente contenedores `.vogel-work-section:empty` (`display: none`) para no introducir separaciones residuales cuando una sección opcional o condicionada por RBAC (p. ej. `*Capture` sin permiso `Create`) no emite nodos en el DOM.
  - Ajustar ritmos verticales internos (`gap` y paddings compactos dentro de `WorkViewFrame`) y fallback responsivo en pantallas pequeñas/móviles para preservar un área cómoda de lectura en `ListFrame`.
  - Ajustar `AdmPrivList.razor.css` y `.vogel-op-secundaria-list` para que se comporten como contenedores flexibles (`flex: 1 1 auto; min-height: 0`), manteniendo fijos sus encabezados de panel/filtro y desplazando únicamente el listado/árbol de registros.
- **Pruebas Automatizadas (`Vogel.Tests`):**
  - Ampliar `WorkViewFrameTests` con pruebas de renderizado HTML (`HtmlRenderer`) que verifiquen el orden exacto `InfoFrame` → `CaptureFrame` → `FilterFrame` → `ListFrame` (tanto por `RenderFragment` explícitos como por `BlockWork.ViewSet`), la separación de `FilterFrame` respecto del bloque maestro y las reglas CSS estructurales de layout y scroll.

### Fuera de Alcance
- Cambios en contratos compartidos (`Vogel.Shared`), controladores o servicios del BFF (`Vogel.Server`) o endpoints de MicroID.
- Modificaciones funcionales o de negocio en formularios de creación/edición (`*Form.razor`), modales (`AdmUserSystemsModal`, `AdmUserRolesModal`, `AdmRolePrivilegesModal`) o vistas de menú (`MainView`, `SecondaryMenuPage`).

---

## 4. Diseño UI y Arquitectura de Layout

### 4.1 Jerarquía y Cadena Flex de `WorkViewFrame`
```text
.vogel-shell (100vh / 100dvh)
 ├── header.vogel-header                  [60px, flex-shrink: 0]
 ├── div.vogel-body > .vogel-page-content [flex: 1, min-height: 0, padding: 0 con WorkViewFrame]
 │    └── div.vogel-work-view-frame       [height: calc(100dvh - 100px), overflow: hidden, flex-col]
 │         ├── header.vogel-header-work   [60px, flex-shrink: 0]
 │         ├── main.vogel-work-view-frame__body [padding-top: 0, flex: 1, min-height: 0, overflow: hidden]
 │         │    └── div.vogel-work-view-frame__container [flex: 1, min-height: 0, flex-col]
 │         │         ├── 1. Bloque Maestro (InfoFrame + Alert/Toolbar ActionSet) [flex-shrink: 0]
 │         │         ├── 2. .vogel-work-section--capture (CaptureFrame)          [flex-shrink: 0]
 │         │         ├── 3. .vogel-work-section--filter  (FilterFrame)           [flex-shrink: 0]
 │         │         └── 4. .vogel-work-section--list    (ListFrame)             [flex: 1, min-height: 0, overflow: hidden]
 │         │              ├── (ListViewFrame)
 │         │              │    ├── .vogel-list-view-frame__table-wrapper [flex: 1, min-height: 0, overflow-y: auto]
 │         │              │    │    └── table.vogel-table
 │         │              │    │         ├── thead.vogel-table__head > th [position: sticky, top: 0, z-index: 3]
 │         │              │    │         └── tbody.vogel-table__body      [registros desplazables]
 │         │              │    └── .vogel-pagination                      [flex-shrink: 0, visible abajo]
 │         │              └── (AdmPrivList - Vista Árbol)
 │         │                   └── .adm-priv-tree-grid [flex: 1, min-height: 0]
 │         │                        ├── .adm-priv-tree-panel__header / #dropZoneRoot [flex-shrink: 0, visibles]
 │         │                        └── .adm-priv-tree-wrap                          [flex: 1, min-height: 0, overflow-y: auto]
 │         └── footer.vogel-work-view-frame__footer (opcional) [flex-shrink: 0]
 └── footer.vogel-footer                  [40px, flex-shrink: 0]
```

### 4.2 Vistas Impactadas Transversalmente
Al realizarse el ajuste directamente sobre `WorkViewFrame`, `ListViewFrame` y `app.css` (más adaptación flex en `AdmPrivList` y `OpSecundariaListFrame`), el comportamiento aplica de manera uniforme en:
- **Administración de Sistemas** (`/admsec/system` — `AdmSystem`)
- **Administración de Roles** (`/admsec/role` — `AdmRole`)
- **Administración de Usuarios** (`/admsec/user` — `AdmUser`)
- **Administración de Privilegios** (`/admsec/priv` — `AdmPriv`)
- **Vistas de Trabajo Demo / Autónomas** (`/work/{Codename}` — `WorkView`, `/work/auto/{Codename}` — `BlockWorkView`)
- Cualquier nuevo módulo CRUD construido sobre `WorkViewFrame`.

---

## 5. Requisitos de Seguridad de la Información (InfoSec)
1. **Preservación estricta de controles RBAC en DOM (OWASP A01):**
   - La reorganización de `WorkViewFrame` debe mantener intactas todas las condiciones de autorización (`<AuthorizeView>` en `ActionSet` y directivas `@if (CanCreate)`, `@if (CanRead)`, `@if (CanModify)` dentro de los componentes `*Capture` y `*List`).
   - Ningún control restringido por permisos puede ocultarse mediante CSS; la regla `.vogel-work-section:empty { display: none; }` únicamente evita huecos de layout cuando Razor ya omitió legítimamente el renderizado del componente hijo en el DOM.
2. **Prevención de XSS y cumplimiento de CSP (OWASP A03 / A05):**
   - Cero uso de `MarkupString` o inyección de HTML/JS inline; todos los estilos residen en hojas `.css` estáticas/aisladas compatibles con `SecurityHeadersMiddleware`.
   - Mantener íconos exclusivamente desde `wwwroot/icons/*.svg`.
3. **Desacoplamiento y paridad `Api` / `Mock`:**
   - Cero cambios en endpoints BFF ni URLs hardcodeadas; funcionamiento idéntico bajo `AuthProvider = "Api"` (MicroID) y `AuthProvider = "Mock"`.

---

## 6. Criterios de Aceptación
- **CA-01 (Orden de secciones):** En toda vista basada en `WorkViewFrame` (tanto por `RenderFragment` como por `BlockWork.ViewSet`), las secciones del cuerpo se renderizan en el orden exacto: `InfoFrame` → `CaptureFrame` → `FilterFrame` → `ListFrame`, quedando `FilterFrame` fuera de `.vogel-work-master-sticky`.
- **CA-02 (Eliminación de espacio superior y desplazamiento):** No existe espacio de separación vertical entre `.vogel-header-work` y `.vogel-work-view-frame__container` (`padding-top: 0` en `.vogel-work-view-frame__body`), y al hacer scroll no se produce desplazamiento del contenedor maestro ni de la página.
- **CA-03 (Scroll exclusivo de registros en `ListViewFrame`):** En las vistas tabulares (`AdmSystem`, `AdmRole`, `AdmUser`, `WorkView`, `BlockWorkView`), al hacer scroll únicamente se desplazan las filas (`<tbody>`) dentro de `.vogel-list-view-frame__table-wrapper`, permaneciendo visibles `HeaderWork`, `InfoFrame`, `CaptureFrame`, `FilterFrame`, los títulos de columna (`<thead>` / `<th>` sticky) y la barra `.vogel-pagination`.
- **CA-04 (Scroll exclusivo de registros en vistas no tabulares de `ListFrame`):** En `AdmPriv` (`/admsec/priv`), `HeaderWork`, `AdmPrivInfo`, `AdmPrivCapture`, `AdmPrivFilter` y los títulos de los paneles (`"Árbol de Privilegios"` y `"Detalle y Acciones"`) permanecen visibles sin scroll de página, desplazándose únicamente los nodos dentro de `.adm-priv-tree-wrap` (y el detalle interno si excede el alto).
- **CA-05 (Secciones vacías por RBAC sin huecos visuales):** Cuando un usuario autenticado no posee permiso `Create` (por lo que `*Capture` no renderiza botones en el DOM) o cuando `ShowInfo` es `false` sin toolbar activa, no quedan tarjetas vacías ni márgenes dobles en `WorkViewFrame`.
- **CA-06 (Calidad, pruebas, InfoSec y QA):** `dotnet build Vogel.slnx -c Release` compila con `0` errores y `0` advertencias, `dotnet test Vogel.slnx -c Release --no-build` aprueba al 100%, y el cambio cuenta con dictamen **APROBADO** de `vogel-infosec-guardian` y `vogel-qa-verifier` en modos `Api` y `Mock`.
