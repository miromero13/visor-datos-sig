# Sistema de diseño — VisorDatosSIG y Alerta Cruceña

Sincronizado el 2026-12-09, solo lectura, sin editar código fuente. Cada valor nombra su archivo de origen.
Las pantallas de Alerta Cruceña usan los tokens de **Alerta · Sala de situación**; los del tablero de NextLogs
se registran porque el canvas los detecta como fuentes, pero pertenecen a otro producto (`NextLogs/servidor_mapas`)
y no se usan en Alerta.

## Alerta · Sala de situación — color

Origen: `frontend/src/Presentation/Components/Alerta/Sala/salaStyles.ts` y
`frontend/src/Presentation/Components/Alerta/Sala/SalaDeSituacion.tsx` (fondo de página).

| Token | Valor | Uso |
| --- | --- | --- |
| `sala.page` | `#0a0d11` | Fondo de la Sala (`SalaDeSituacion.tsx`) |
| `sala.panel` | `#11161d` | Superficie de paneles, borde `white/10` |
| `sala.control` | `#18202a` | Fondo de campos y selectores, borde `white/15` |
| `sala.text` | `#e7edf3` | Texto principal |
| `sala.muted` | `#a2afbc` | Texto secundario |
| `sala.dim` | `#8794a1` | Texto terciario y metadatos |
| `sala.label` | `#8e9cab` | Etiquetas en mayúsculas de formularios |
| `sala.primary` | `#5fd4e6` | Acción principal y foco; hover `#8be3f0` |
| `sala.primary-ink` | `#06222a` | Texto sobre la acción principal |
| `sala.danger` | `#ff6b6b` | Borde de acción destructiva, al 60 % |
| `sala.danger-ink` | `#ffb3b3` | Texto de error y de acción destructiva |

## Alerta · estados del incidente

Origen: `frontend/src/Presentation/Components/Alerta/Sala/salaStyles.ts` (`COLOR_ESTADO`).

| Token | Valor | Uso |
| --- | --- | --- |
| `estado.Pendiente` | `#f5b04a` | Reporte sin revisar |
| `estado.Validado` | `#5fd4e6` | Revisado y publicado |
| `estado.Derivado` | `#b28dff` | Enviado a una cuadrilla |
| `estado.Resuelto` | `#62d69e` | Cerrado con solución |
| `estado.Expirado` | `#8794a1` | Vencido; igual que Rechazado y Fusionado |

## Alerta · capas del mapa

Origen: `frontend/src/Infrastructure/Maps/alertaLayers.ts`.

| Token | Valor | Uso |
| --- | --- | --- |
| `COLOR_SALA_BLOQUEO` | `#ff6b6b` | Tramo bloqueado |
| `COLOR_SALA_PENALIZACION` | `#f59e0b` | Tramo penalizado |
| `COLOR_SALA_TRAMO_PROPUESTO` | `#5fd4e6` | Tramo propuesto al validar o re-mapear |
| `COLOR_ORDEN_ABIERTA` | `#62d69e` | Anillo de orden abierta |
| `COLOR_ORDEN_OBSERVADA` | `#ff8a3d` | Anillo de orden observada |
| `COLOR_EJECUCION` | `#ffffff` | Punto de ejecución de cuadrilla, borde `#0a0d11` |

## Alerta · tipografía, forma y espaciado

Origen: `frontend/src/main.tsx` (fuente) y clases de `salaStyles.ts`.

| Token | Valor | Uso |
| --- | --- | --- |
| `font.family` | `Inter` 400/500/600/700 | Autoalojada con `@fontsource/inter`; en artboards se usa la pila del sistema |
| `radius.panel` | `12px` | `rounded-xl` de paneles |
| `radius.control` | `8px` | `rounded-lg` de botones y campos |
| `control.height` | `36px` | `h-9` de botones y campos |
| `type.label` | `12px` semibold, mayúsculas, tracking amplio | `sala.label` |
| `type.body` | `14px` | `text-sm` de paneles |

## Tablero NextLogs (fuente detectada, no se usa en Alerta)

Origen: `NextLogs/servidor_mapas/frontend/dashboard-react/src/index.css` líneas 3–16 y
`NextLogs/servidor_mapas/frontend/dashboard-react-test/src/index.css` (mismos valores).

| Token | Valor | Uso |
| --- | --- | --- |
| `--bg-primary` | `#080c16` | Fondo |
| `--bg-card` | `rgba(13, 20, 38, 0.75)` | Tarjetas |
| `--border-color` | `rgba(255, 255, 255, 0.08)` | Bordes |
| `--accent-color` | `#3b82f6` | Acento |
| `--accent-glow` | `rgba(59, 130, 246, 0.4)` | Brillo del acento |
| `--success-color` | `#10b981` | Éxito |
| `--success-glow` | `rgba(16, 185, 129, 0.3)` | Brillo de éxito |
| `--danger-color` | `#ef4444` | Peligro |
| `--danger-glow` | `rgba(239, 68, 68, 0.3)` | Brillo de peligro |
| `--text-main` | `#f3f4f6` | Texto |
| `--text-muted` | `#9ca3af` | Texto secundario |

La fuente `Outfit` de ese tablero se carga desde Google Fonts; no se usa en artboards.
Sin tokens de espaciado o radio compartidos; el radio de los popups de Leaflet es `8px` fijo.

## Reglas de componentes de Alerta

- Los paneles son superficies `sala.panel` con borde `white/10`; el texto nunca va sobre una textura.
- La acción principal usa `sala.primary` con texto `sala.primary-ink`; la secundaria es contorno `white/15`.
- Las acciones destructivas son contorno `sala.danger` con texto `sala.danger-ink`.
- El estado nunca se comunica solo con color: va con su nombre (`Pendiente`, `Validado`…).
- Textos de interfaz en voseo cruceño («Reportá», «Indicá»).
- Datos reales en producción; en prototipos, los datos de ejemplo se marcan como tales.
- El mapa muestra siempre la atribución `© OpenStreetMap contributors`.
