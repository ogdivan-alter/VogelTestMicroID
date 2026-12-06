# Plan de Implementación: Visibilidad de Mensajes en Formularios e Íconos Faltantes

- **Requerimiento:** [Requerimiento_FormMessagesAndMissingIcons.md](./Requerimiento_FormMessagesAndMissingIcons.md)
- **Issue de referencia:** `#24`
- **Rama de trabajo:** `ui-form-messages-icons`

---

## Tablero de Seguimiento General

| Fase | Descripción | Estado | Responsable |
|---|---|---|---|
| **Fase 1** | Extensión de `HeaderWork` y estilos CSS responsive para mensajes en la franja superior | Completada | Dev Frontend |
| **Fase 2** | Creación de íconos SVG faltantes y homologación de íconos/botones en vistas | Completada | Dev Frontend |
| **Fase 3** | Migración de confirmación de salida, mensajes de éxito y error a `HeaderWork` en todos los formularios | Completada | Dev Frontend |
| **Fase 4** | Pruebas automatizadas (integridad de íconos SVG + bUnit de `HeaderWork` y formularios) | Completada | Dev / QA |
| **Fase 5** | Auditoría de Seguridad de la Información (`vogel-infosec-guardian`) | Completada | InfoSec |
| **Fase 6** | Verificación QA End-to-End (`vogel-qa-verifier`) y cierre RFC / PR | Completada | QA / Analista |

---

## Detalle de Fases y Tareas

### Fase 1 — Extensión de `HeaderWork` y Estilos CSS
- [x] **T1.1** Agregar el parámetro `[Parameter] public RenderFragment? BannerContent { get; set; }` en `Vogel.Client/Components/Frames/HeaderWork.razor.cs` y renderizar el contenedor `.vogel-header-work__banner` dentro de `.vogel-header-work__container` en `HeaderWork.razor`.
- [x] **T1.2** Incorporar estilos en `Vogel.Client/wwwroot/css/app.css` para `.vogel-header-work--has-banner`, `.vogel-header-work__banner`, `.vogel-header-banner--confirm`, `.vogel-header-banner--success`, `.vogel-header-banner--error` y su comportamiento responsive (`flex-wrap: wrap`, `min-height: var(--header-work-height)`, alto contraste y botones compactos).
- [x] **T1.3** Verificar que `HeaderWork` sin `BannerContent` conserve intacta su geometría y comportamiento en `WorkViewFrame`, `SecondaryMenuPage` y `SecondaryView`.

### Fase 2 — Creación de Íconos SVG Faltantes y Homologación
- [x] **T2.1** Crear los 5 íconos SVG faltantes referenciados en código dentro de `Vogel.Client/wwwroot/icons/`:
  - `entre_aqui.svg`
  - `work.svg`
  - `op2.svg`
  - `rep_daily.svg`
  - `rep_monthly.svg`
- [x] **T2.2** Crear los íconos SVG complementarios del catálogo y los nombres usados en semilla de MicroID en `Vogel.Client/wwwroot/icons/`:
  - `calendar.svg`, `shield.svg`, `user.svg`, `building.svg`, `person-check.svg`
  - Normalizar nombres simples de íconos (p. ej. `user` → `icons/user.svg`) al renderizar menús (`MainMenu` / `SecondaryMenu`) para evitar 404.
- [x] **T2.3** Validar que todos los SVG creados cumplan el estándar visual (`viewBox="0 0 24 24"`, `stroke="#ffffff"`, `stroke-width="2"`, `fill="none"`) y las reglas InfoSec (sin scripts, event handlers ni referencias externas).
- [x] **T2.4** Reemplazar `<svg>` inline redundantes por `<img src="icons/..." />` en `AdmRoleFilter.razor`, `AdmSystemFilter.razor`, `AdmUserFilter.razor`, `FormMockView.razor` (calendario) y formularios administrativos.

### Fase 3 — Migración de Mensajes a `HeaderWork` en Formularios
- [x] **T3.1** Migrar `ShowExitConfirm`, `SuccessMessage` y `ErrorMessage` al `BannerContent` de `HeaderWork` en `AdmPrivForm.razor`, retirándolos del cuerpo con scroll.
- [x] **T3.2** Migrar `ShowExitConfirm`, `SuccessMessage` y `ErrorMessage` al `BannerContent` de `HeaderWork` en `AdmRoleForm.razor` y homologar sus botones de acción/inactivación al estándar `.vogel-btn` + íconos.
- [x] **T3.3** Migrar `ShowExitConfirm`, `SuccessMessage` y `ErrorMessage` al `BannerContent` de `HeaderWork` en `AdmSystemForm.razor` y homologar sus botones de acción/inactivación al estándar `.vogel-btn` + íconos.
- [x] **T3.4** Migrar `ShowExitConfirm`, `SuccessMessage` y `ErrorMessage` al `BannerContent` de `HeaderWork` en `AdmUserForm.razor` y homologar sus botones de acción/desasociación al estándar `.vogel-btn` + íconos.
- [x] **T3.5** Migrar el mensaje de éxito (`_showSuccessAlert`) al `BannerContent` de `HeaderWork` en `FormMockView.razor`.

### Fase 4 — Pruebas Automatizadas (`Vogel.Tests`)
- [x] **T4.1** Crear pruebas unitarias de integridad de catálogo de íconos verificando que todas las rutas `icons/*.svg` referenciadas en `Vogel.Client` y `Vogel.Shared` existan físicamente en `Vogel.Client/wwwroot/icons/` y no contengan vectores XSS (`<script`, `on*`, `foreignObject`, `javascript:`).
- [x] **T4.2** Crear pruebas bUnit para `HeaderWork` verificando renderizado con y sin `BannerContent`.
- [x] **T4.3** Crear/actualizar pruebas bUnit de formularios verificando que la confirmación de salida (`ShowExitConfirm`) y los mensajes de éxito (`SuccessMessage`) se renderizan dentro de `<header class="vogel-header-work">`.
- [x] **T4.4** Ejecutar `dotnet test` sobre toda la solución y confirmar 100% de pruebas en verde.

### Fase 5 — Auditoría InfoSec (`vogel-infosec-guardian`)
- [x] **T5.1** Ejecutar auditoría de `vogel-infosec-guardian` sobre los cambios de `HeaderWork`, formularios, CSS y todos los archivos `.svg` nuevos.
- [x] **T5.2** Remediar cualquier hallazgo reportado y registrar dictamen **APROBADO**.

### Fase 6 — Verificación QA End-to-End (`vogel-qa-verifier`) y Cierre
- [x] **T6.1** Ejecutar verificación QA End-to-End en navegador real (formularios con scroll largo, clic en Salir con cambios sin guardar, guardado exitoso, verificación de 0 errores 404 en carga de íconos y pruebas responsive).
- [x] **T6.2** Registrar resultado QA aprobado y, tras aprobación del usuario, archivar RFC en `VogelTestMicroID-Docs`, limpiar `reqs/` y abrir Pull Request hacia `main` vinculando `Closes #24`.

---

## Registro de Seguimiento

| Fecha | Fase | Evento / Evidencia |
|---|---|---|
| 2026-12-06 | Levantamiento | Issue `#24` analizado, rama `ui-form-messages-icons` creada desde `origin/main` y documentos iniciales generados en `reqs/` pendientes de aprobación del usuario. |
| 2026-12-06 | Fase 1 | `HeaderWork.razor` / `.razor.cs` extendido con `BannerContent` y estilos responsive `.vogel-header-banner--confirm/success/error` en `app.css`. |
| 2026-12-06 | Fase 2 | Creados 10 íconos SVG faltantes/semilla (`entre_aqui`, `work`, `op2`, `rep_daily`, `rep_monthly`, `calendar`, `shield`, `user`, `building`, `person-check`), agregado `IconPathHelper` para normalizar nombres simples en menús y reemplazados `<svg>` inline en filtros y `FormMockView`. |
| 2026-12-06 | Fase 3 | Migrados `ShowExitConfirm`, `SuccessMessage` y `ErrorMessage` al `BannerContent` de `HeaderWork` en `AdmPrivForm`, `AdmRoleForm`, `AdmSystemForm`, `AdmUserForm` y `FormMockView` (`c516eac`). |
| 2026-12-06 | Fase 4 | `HeaderWorkAndIconsTests.cs`: integridad de catálogo SVG + `IconPathHelper` + `HeaderWork` + verificación de los 5 formularios (`dotnet build -c Release` 0 errores/0 advertencias; `dotnet test` 384/384 en verde). |
| 2026-12-06 | Fase 5 | `vogel-infosec-guardian`: remediado hallazgo en `IconPathHelper.ResolveIconSrc` con allowlist estricta (`^[a-zA-Z0-9_-]+$` y `^/?icons/[a-zA-Z0-9_-]+\.svg$`), ampliadas pruebas de vectores maliciosos y eliminado duplicado untracked (`379/379` pruebas en verde) → dictamen **APROBADO** (0 Críticos, 0 Altos, 0 Medios). |
| 2026-12-06 | Fase 6 | `vogel-qa-verifier`: **APROBADO** (`dotnet build -c Release` 0 errores/0 advertencias; `dotnet test` 379/379; los 10 nuevos SVG respondieron `200 OK` `image/svg+xml`; las 5 rutas de formularios y `/css/app.css` `200 OK`; modo `Mock` validado con `401` sin token y `200 OK` en login + endpoints BFF con `Cache-Control: no-store, no-cache`; `MICROID` limpio y 0 procesos residuales). |
