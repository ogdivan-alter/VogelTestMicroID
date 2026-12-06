# Plan de Implementación: Reorganización de Secciones y Aislamiento de Scroll en `WorkViewFrame`

## Tablero General

| Fase | Descripción | Estado |
|---|---|---|
| Fase 1 | Reestructuración de `WorkViewFrame` y `ListViewFrame` (`Vogel.Client`) | `[x]` Completada |
| Fase 2 | Ajustes CSS de layout fijo sin espacio superior y scroll aislado (`app.css`, `AdmPrivList`, `OpSecundariaListFrame`) | `[x]` Completada |
| Fase 3 | Pruebas Automatizadas (`Vogel.Tests`) y compilación limpia | `[x]` Completada |
| Fase 4 | Auditoría de Seguridad de la Información (`vogel-infosec-guardian`) | `[x]` Completada |
| Fase 5 | Verificación QA End-to-End en modos `Api` y `Mock` (`vogel-qa-verifier`) | `[x]` Completada |

---

## Fase 1: Reestructuración de `WorkViewFrame` y `ListViewFrame` (`Vogel.Client`)
- `[x]` **T1.1:** Actualizar `Vogel.Client/Components/Frames/WorkViewFrame.razor` y `WorkViewFrame.razor.cs` (manteniendo esquema Code-Behind) para:
  - Renderizar las secciones del cuerpo en el orden estricto `InfoFrame` → `CaptureFrame` → `FilterFrame` → `ListFrame` (más `ChildContent` opcional al final).
  - Extraer `FilterFrame` fuera de `.vogel-work-master-sticky`.
  - Condicionar el renderizado de `.vogel-work-master-sticky` (`HasMasterContent`) para evitar cajas vacías cuando `ShowInfo == false`, sin `_actionMessage` y con `ShowActionToolbar == false`.
- `[x]` **T1.2:** Revisar `Vogel.Client/Components/Frames/ListViewFrame.razor` y `Vogel.Client/Pages/Demo/WorkView.razor` para asegurar que el overlay de carga permanezca centrado sobre el área visible durante el scroll interno de `.vogel-list-view-frame__table-wrapper` y que los comentarios/estructura reflejen el orden estándar de `WorkViewFrame`.

## Fase 2: Ajustes CSS de Layout Fijo y Scroll Aislado (`Vogel.Client`)
- `[x]` **T2.1:** Actualizar la sección 13 de `Vogel.Client/wwwroot/css/app.css` (`.vogel-work-view-frame`, `.vogel-work-view-frame__body`, `.vogel-work-view-frame__container`, `.vogel-work-master-sticky`, `.vogel-work-section`):
  - Eliminar el espacio superior entre `.vogel-header-work` y `.vogel-work-view-frame__container` (`padding-top: 0` en `.vogel-work-view-frame__body` y `padding: 0` en `.vogel-page-content:has(.vogel-work-view-frame)`).
  - Fijar `.vogel-work-view-frame` al alto exacto disponible del viewport (`calc(100vh - var(--header-height) - var(--footer-height))` y `100dvh`) con `overflow: hidden`, asignando `flex-shrink: 0` a `.vogel-header`, `.vogel-footer`, `.vogel-header-work` y secciones superiores (`Info`, `Capture`, `Filter`, `Footer`), `display: none` en `.vogel-work-section:empty`, y `flex: 1 1 auto; min-height: 0; overflow: hidden` en `.vogel-work-view-frame__body`, `.vogel-work-view-frame__container` y `.vogel-work-section--list`.
  - Ajustar el espaciado vertical interno (`gap` y paddings de tarjetas dentro de `WorkViewFrame`) y regla responsiva para resoluciones móviles / alturas reducidas.
- `[x]` **T2.2:** Actualizar los estilos de `ListViewFrame` en `Vogel.Client/wwwroot/css/app.css`:
  - Configurar `.vogel-list-view-frame` (`flex: 1 1 auto; min-height: 0; overflow: hidden; position: relative`) y `.vogel-list-view-frame__table-wrapper` (`flex: 1 1 auto; min-height: 0; overflow-y: auto; overflow-x: auto`).
  - Configurar encabezados fijos en `.vogel-table__head` y `.vogel-table th` (`position: sticky; top: 0; z-index: 3; background: #0c0e14; box-shadow: inset 0 -2px 0 rgba(255, 255, 255, 0.1)`) y `flex-shrink: 0` en `.vogel-pagination`.
- `[x]` **T2.3:** Ajustar `Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmPriv/AdmPrivList.razor.css` y `.vogel-op-secundaria-list` (`app.css` / `OpSecundariaListFrame.razor`) para que operen con `flex: 1 1 auto; min-height: 0`, manteniendo fijos los títulos de panel/filtros y desplazando exclusivamente los nodos del árbol o las filas de tabla.

## Fase 3: Pruebas Automatizadas (`Vogel.Tests`)
- `[x]` **T3.1:** Extender `Vogel.Tests/WorkViewFrameTests.cs` (o agregar pruebas cliente con `HtmlRenderer`) validando:
  - Orden exacto en el HTML renderizado: `vogel-work-section--info` → `vogel-work-section--capture` → `vogel-work-section--filter` → `vogel-work-section--list` tanto con `RenderFragment` directos como mediante resolución dinámica de `BlockWork.ViewSet`.
  - Ubicación de `vogel-work-section--filter` fuera de `.vogel-work-master-sticky`.
  - Omisión de `.vogel-work-master-sticky` cuando `ShowInfo = false` y `ShowActionToolbar = false` sin mensajes activos.
  - Verificación de reglas estructurales en `app.css` y `AdmPrivList.razor.css` (`padding-top: 0` antes de `__container`, `overflow-y: auto` en `__table-wrapper`, `position: sticky` en encabezados de tabla).
- `[x]` **T3.2:** Ejecutar `dotnet build Vogel.slnx -c Release` (`0` errores, `0` advertencias) y `dotnet test Vogel.slnx -c Release --no-build` (`100%` de pruebas superadas).

## Fase 4: Auditoría InfoSec
- `[x]` **T4.1:** Invocar a `vogel-infosec-guardian` para auditar los cambios en `Vogel.Client` y `Vogel.Tests` (preservación de restricciones RBAC en DOM, ausencia de ocultamiento inseguro por CSS de controles no autorizados, cumplimiento CSP y cero XSS).
- `[x]` **T4.2:** Aplicar correcciones inmediatas si se reportan hallazgos.

## Fase 5: Verificación QA End-to-End
- `[x]` **T5.1:** Invocar a `vogel-qa-verifier` para validar compilación Release, suite completa de pruebas y comportamiento End-to-End en modos `Api` (MicroID) y `Mock` sobre `/admsec/system`, `/admsec/role`, `/admsec/user`, `/admsec/priv`, `/work/blockwork-demo` y `/work/auto/op-secundaria`.
- `[x]` **T5.2:** Documentar las evidencias obtenidas en el Registro de Seguimiento.

---

## Registro de Seguimiento
- *2026-12-06:* Creación de la rama dedicada `workviewframe-layout-scroll` desde `origin/main`, análisis técnico de `WorkViewFrame`, `HeaderWork`, `InfoViewFrame`, `ListViewFrame`, `MainLayout`, `app.css`, vistas administrativas (`AdmSystem`, `AdmRole`, `AdmUser`, `AdmPriv`) y generación de los 2 documentos base en `reqs/` pendientes de aprobación del usuario.
- *2026-12-06:* Commit inicial de documentos base en `reqs/` junto con la eliminación del filtro por autorregistro en `AdmSystemFilter.razor` (`2f47079`).
- *2026-12-06:* Fase 1 completada (`WorkViewFrame.razor` / `.razor.cs` reordenado a `Info` → `Capture` → `Filter` → `List` con `HasMasterContent`; overlay de carga en `ListViewFrame.razor` fijado al contenedor externo).
- *2026-12-06:* Fase 2 completada (`app.css` y `AdmPrivList.razor.css`: eliminado espacio superior `2rem` bajo `HeaderWork`, fijado `WorkViewFrame` al alto del viewport sin scroll de página, scroll aislado en `.vogel-list-view-frame__table-wrapper` y `.adm-priv-tree-wrap` con encabezados `sticky` y paginación fija).
- *2026-12-06:* Fase 3 completada (`WorkViewFrameTests.cs`: 3 nuevas pruebas de orden DOM, omisión de `.vogel-work-master-sticky` y reglas CSS; `dotnet build -c Release` 0 errores/0 advertencias; `dotnet test` 353/353 en verde).
- *2026-12-06:* Fase 4 completada (`vogel-infosec-guardian`: **APROBADO** — 0 Críticos, 0 Altos, 0 Medios, 0 Bajos; restricciones RBAC en DOM, CSP, cero XSS e integridad de `MICROID` verificados).
- *2026-12-06:* Fase 5 completada (`vogel-qa-verifier`: **APROBADO** — `dotnet build -c Release` 0 errores/0 advertencias; `dotnet test` 353/353; `200 OK` en `/admsec/system`, `/admsec/role`, `/admsec/user`, `/admsec/priv`, `/work/blockwork-demo`, `/work/auto/op-secundaria` y `/css/app.css` con las nuevas reglas de layout/scroll; modo `Mock` verificado con login `200` y `/api/systems`, `/api/roles`, `/api/users`, `/api/privileges` `200 OK`; `MICROID` limpio y 0 procesos residuales).
