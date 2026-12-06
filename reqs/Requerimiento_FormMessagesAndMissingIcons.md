# Requerimiento: Visibilidad de Mensajes en Formularios e Íconos Faltantes

- **Issue de referencia:** `#24` — *Visibilidad de mensaje en formularios e iconos faltantes*
- **Rama de trabajo:** `ui-form-messages-icons` (creada desde `origin/main`)
- **Módulo / Capa:** `Vogel.Client` (Componentes transversales `HeaderWork`, formularios administrativos y catálogo `wwwroot/icons/*.svg`) + `Vogel.Tests`

---

## 1. Propósito y Diagnóstico

### 1.1 Problema 1 — Mensajes ocultos por scroll en vistas de formulario
En los formularios de administración (`AdmPrivForm`, `AdmRoleForm`, `AdmSystemForm`, `AdmUserForm`) y en el formulario demo (`FormMockView`), la franja superior `HeaderWork` (`.vogel-header-work`) utiliza `position: sticky; top: var(--header-height); z-index: 30;`, manteniéndose siempre visible junto con el botón **Salir**.

Sin embargo, los bloques de:
- Confirmación de salida sin guardar cambios (`ShowExitConfirm`: botones *"Salir sin guardar"* y *"Continuar editando"*),
- Mensajes de éxito (`SuccessMessage`, por ejemplo tras guardar o inactivar/desasociar), y
- Mensajes de error general (`ErrorMessage`)

se renderizan actualmente dentro de `<main class="vogel-form-mock-body">`, en la parte superior del contenido con scroll. Cuando el usuario desplaza el formulario hacia abajo (por ejemplo para presionar el botón **Guardar** al final del formulario o al hacer clic en **Salir** desde una posición desplazada), dichos mensajes quedan **fuera del área visible**, dando la impresión de que el botón no respondió o de que la operación no generó confirmación.

### 1.2 Problema 2 — Íconos SVG faltantes y referencias pendientes
Tras inspeccionar todo el código fuente (`Vogel.Client`, `Vogel.Shared`, `Vogel.Server`), se identificaron:
1. **Referencias rotas (archivos `.svg` inexistentes en `Vogel.Client/wwwroot/icons/`):**
   - `icons/entre_aqui.svg` (referenciado en `Vogel.Client/Pages/Demo/EntreAquiView.razor`)
   - `icons/work.svg` (referenciado en `Vogel.Shared/Services/MockDataService.cs`)
   - `icons/op2.svg` (referenciado en `Vogel.Shared/Services/MockDataService.cs`)
   - `icons/rep_daily.svg` (referenciado en `Vogel.Shared/Services/MockDataService.cs`)
   - `icons/rep_monthly.svg` (referenciado en `Vogel.Shared/Services/MockDataService.cs`)
2. **Íconos del catálogo pendientes / `<svg>` inline duplicados:**
   - `icons/calendar.svg` (actualmente SVG inline en `FormMockView.razor`).
   - `icons/shield.svg` (referenciado como ejemplo en el placeholder del campo Ícono de `AdmPrivForm.razor` y útil para opciones de Seguridad).
   - Formularios y filtros administrativos (`AdmRoleForm`, `AdmSystemForm`, `AdmUserForm`, `AdmRoleFilter`, `AdmSystemFilter`, `AdmUserFilter` y modales de asignación) aún contienen `<svg>` inline para alertas (`check-circle.svg`, `alert-circle.svg`), chevrons (`chevron-down.svg`), búsqueda (`search.svg`) o botones sin ícono estándar `.vogel-btn` (a diferencia de `AdmPrivForm`, que ya sigue el estándar).

---

## 2. Alcance

### 2.1 Incluido
1. **Extensión de `HeaderWork` (`Vogel.Client/Components/Frames/HeaderWork.razor` y `.razor.cs`):**
   - Incorporar una ranura opcional (`[Parameter] public RenderFragment? BannerContent { get; set; }`) dentro de `.vogel-header-work__container`, en la misma franja horizontal donde se ubica el título y el botón **Salir**.
   - Ajustar `.vogel-header-work` en `Vogel.Client/wwwroot/css/app.css` para que soporte contenido contextual compacto (confirmación de salida, éxito y error) con contraste accesible sobre el fondo oscuro `#0c0e14`, permitiendo expansión ordenada (`min-height: var(--header-work-height); height: auto; flex-wrap: wrap;`) en resoluciones medianas o pequeñas sin recortar texto ni botones.
2. **Visibilidad en la franja `HeaderWork` en todas las vistas de formulario:**
   - `Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmPriv/AdmPrivForm.razor`
   - `Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmRole/AdmRoleForm.razor`
   - `Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmSystem/AdmSystemForm.razor`
   - `Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmUser/AdmUserForm.razor`
   - `Vogel.Client/Pages/Demo/FormMockView.razor`
   - En todos estos formularios:
     - Al hacer clic en **Salir** con cambios sin guardar (`ShowExitConfirm`), la confirmación con las acciones **"Salir sin guardar"** y **"Continuar editando"** se muestra **en la misma franja `HeaderWork`** donde está el botón Salir.
     - Cuando existe un mensaje de éxito (`SuccessMessage` o `_showSuccessAlert`), este se muestra **en la misma franja `HeaderWork`** con ícono `icons/check-circle.svg` y botón de cierre (`×`).
     - Cuando existe un mensaje de error general (`ErrorMessage`), también se muestra **en la misma franja `HeaderWork`** con ícono `icons/alert-circle.svg` y botón de cierre (`×`), garantizando que ningún feedback tras pulsar Guardar quede oculto por scroll.
     - Prioridad visual cuando coexisten estados: si `ShowExitConfirm` está activo, tiene prioridad inmediata en la franja (y al cancelar o guardar vuelve a mostrarse el estado correspondiente si aplica).
3. **Creación de íconos SVG faltantes en `Vogel.Client/wwwroot/icons/`:**
   - Crear los 5 archivos SVG faltantes referenciados en código:
     - `entre_aqui.svg`
     - `work.svg`
     - `op2.svg`
     - `rep_daily.svg`
     - `rep_monthly.svg`
   - Crear los 2 archivos SVG complementarios identificados en la UI:
     - `calendar.svg`
     - `shield.svg`
   - Todos los SVG deben seguir el estándar de catálogo de Vogel (`xmlns="http://www.w3.org/2000/svg"`, `viewBox="0 0 24 24"`, `width="24" height="24"`, `fill="none"`, `stroke="#ffffff"`, `stroke-width="2"`, `stroke-linecap="round"`, `stroke-linejoin="round"`).
4. **Homologación de íconos y botones en formularios y vistas administrativas:**
   - Reemplazar `<svg>` inline en `AdmRoleForm`, `AdmSystemForm`, `AdmUserForm` y `FormMockView` por `<img src="icons/..." alt="" aria-hidden="true" ... />`.
   - Homologar los botones de confirmación de salida, inactivación/desasociación y guardado en `AdmRoleForm`, `AdmSystemForm` y `AdmUserForm` al estándar `.vogel-btn` con íconos del catálogo (`save.svg`, `plus.svg`, `trash.svg`, `exit.svg`, `close.svg`) como ya implementa `AdmPrivForm`.
   - Reemplazar los `<svg>` inline de búsqueda en `AdmRoleFilter`, `AdmSystemFilter` y `AdmUserFilter` por `icons/search.svg`.
5. **Pruebas automatizadas (`Vogel.Tests`):**
   - Prueba de integridad de íconos: verificar que toda referencia `icons/*.svg` en `Vogel.Client` y `Vogel.Shared` corresponda a un archivo físico existente en `Vogel.Client/wwwroot/icons/` y cumpla las reglas de seguridad SVG.
   - Pruebas bUnit de `HeaderWork` y formularios verificando que la confirmación de salida y los mensajes de éxito se renderizan dentro de `<header class="vogel-header-work">`.

### 2.2 Fuera de Alcance
- Cambios en controladores BFF (`Vogel.Server`), servicios de MicroID, contratos DTO (`Vogel.Shared`) o base de datos.
- Modificación del diseño de alertas dentro de listados (`Adm*List.razor`) o en la vista de autenticación/cambio de contraseña (`Login.razor`, `ChangePasswordView.razor`), que no utilizan `HeaderWork`.
- Rediseño del layout de `WorkViewFrame` (ya cubierto en PR `#23`).

---

## 3. Diseño UI y Arquitectura

### 3.1 Estructura de `HeaderWork`
```html
<header class="vogel-header-work" style="background-color: @Color;" role="banner">
    <div class="vogel-header-work__container">
        <div class="vogel-header-work__title-wrapper">
            <h2 class="vogel-header-work__title">@Title</h2>
        </div>

        @if (BannerContent is not null)
        {
            <div class="vogel-header-work__banner" aria-live="polite">
                @BannerContent
            </div>
        }

        <div class="vogel-header-work__actions">
            <button type="button" class="vogel-btn vogel-btn--header" ...>
                <img src="icons/exit.svg" alt="" aria-hidden="true" class="vogel-btn__icon" />
                <span>@TextExit</span>
            </button>
        </div>
    </div>
</header>
```

### 3.2 Variantes visuales en la franja (`app.css`)
- **`.vogel-header-banner--confirm` (Confirmación de salida):** fondo semitransparente cálido/alerta con borde visible y alto contraste sobre `#0c0e14`, texto conciso (*"¿Salir sin guardar cambios?"*) y botones compactos:
  - **Salir sin guardar** (`.vogel-btn vogel-btn--danger vogel-btn--sm` + `icons/exit.svg`)
  - **Continuar editando** (`.vogel-btn vogel-btn--header vogel-btn--sm` o secundaria legible sobre fondo oscuro)
- **`.vogel-header-banner--success` (Mensaje de éxito):** píldora/barra compacta verde esmeralda de alto contraste con `icons/check-circle.svg`, texto del mensaje y botón cerrar (`×`) con `aria-label="Cerrar alerta"`.
- **`.vogel-header-banner--error` (Mensaje de error):** píldora/barra compacta roja de alto contraste con `icons/alert-circle.svg`, texto del mensaje y botón cerrar (`×`) con `aria-label="Cerrar alerta"`.
- **Responsive:** en pantallas `< 1024px`, `.vogel-header-work__container` permite `flex-wrap: wrap` y `.vogel-header-work__banner` ocupa `flex: 1 1 100%; order: 3;` sin superponerse con el título ni con el botón Salir, manteniendo la franja `position: sticky` siempre visible.

### 3.3 Principios de Arquitectura Vogel
- **Code-Behind estricto:** toda lógica de `HeaderWork` y formularios permanece en `.razor.cs`.
- **Cero impacto en vistas que no pasan `BannerContent`:** `WorkViewFrame`, `SecondaryMenuPage` y `SecondaryView` conservan exactamente su renderizado y altura actual (`--header-work-height`) cuando `BannerContent` es `null`.
- **Cero URLs hardcodeadas:** todas las referencias a íconos son rutas relativas `icons/<nombre>.svg`.

---

## 4. Contratos BFF / MicroID

No aplica modificación de endpoints ni contratos DTO. La comunicación BFF ↔ MicroID permanece intacta.

---

## 5. Requisitos de Seguridad de la Información (InfoSec)

1. **Seguridad de activos SVG:** Ningún archivo `.svg` nuevo o existente en `Vogel.Client/wwwroot/icons/` podrá contener etiquetas `<script>`, `<foreignObject>`, atributos de eventos (`on*`), `javascript:`, `data:` URIs ni referencias externas (`href`/`xlink:href` a URLs externas).
2. **Prevención de XSS en mensajes de la franja:** Todos los textos (`SuccessMessage`, `ErrorMessage`, confirmación de salida) deben renderizarse mediante expresiones Razor estándar (`@SuccessMessage`), prohibido el uso de `MarkupString`.
3. **Preservación de RBAC en DOM:** La reubicación de mensajes a `HeaderWork` y la homologación de botones no deben alterar ninguna condición de autorización (`IsRouteAuthorized`, `CanSubmitForm`, `CanShowDeactivateSection`, etc.).
4. **Auditoría obligatoria:** Revisión y dictamen formal de `vogel-infosec-guardian` antes del cierre.

---

## 6. Criterios de Aceptación

| ID | Criterio de Aceptación |
|---|---|
| **CA-01** | En todos los formularios administrativos (`AdmPrivForm`, `AdmRoleForm`, `AdmSystemForm`, `AdmUserForm`), al hacer clic en **Salir** con cambios pendientes (independientemente de la posición de scroll), el mensaje de confirmación con los botones **"Salir sin guardar"** y **"Continuar editando"** aparece visible **dentro de la franja sticky `HeaderWork`** junto al botón Salir. |
| **CA-02** | Al confirmar **"Salir sin guardar"** se navega a la vista de retorno del módulo; al hacer clic en **"Continuar editando"** se oculta el mensaje de confirmación y se conservan los datos editados. |
| **CA-03** | En todos los formularios administrativos y en `FormMockView`, al producirse una operación exitosa (creación, actualización, inactivación/desasociación o guardado demo), el mensaje de éxito aparece visible **dentro de la franja sticky `HeaderWork`** con `icons/check-circle.svg` y botón de cierre (`×`), sin requerir hacer scroll hacia arriba. |
| **CA-04** | En los formularios administrativos, los mensajes de error general (`ErrorMessage`) también se muestran visibles dentro de la franja sticky `HeaderWork` con `icons/alert-circle.svg` y botón de cierre (`×`). |
| **CA-05** | Cuando `HeaderWork` no recibe `BannerContent` (vistas `WorkViewFrame`, `SecondaryMenuPage`, `SecondaryView`), mantiene su apariencia y altura original sin regresiones visuales ni estructurales. |
| **CA-06** | Todos los archivos SVG referenciados en `Vogel.Client` y `Vogel.Shared` existen físicamente en `Vogel.Client/wwwroot/icons/` (incluyendo `entre_aqui.svg`, `work.svg`, `op2.svg`, `rep_daily.svg`, `rep_monthly.svg`, además de `calendar.svg` y `shield.svg`), sin respuestas HTTP 404 en el navegador. |
| **CA-07** | Los formularios y filtros administrativos (`AdmRoleForm`, `AdmSystemForm`, `AdmUserForm`, `AdmRoleFilter`, `AdmSystemFilter`, `AdmUserFilter`) usan los íconos del catálogo `wwwroot/icons/*.svg` y el estándar `.vogel-btn` sin `<svg>` inline redundantes. |
| **CA-08** | Todas las pruebas unitarias/bUnit en `Vogel.Tests` pasan en verde (0 fallos), con dictamen **APROBADO** de `vogel-infosec-guardian` y verificación End-to-End **APROBADA** de `vogel-qa-verifier`. |
