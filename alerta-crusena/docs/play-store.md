# Publicación en Google Play (PT-37, PT-48)

Lista para publicar la app Android **Alerta Cruceña** (`com.visordatossig.alerta`) según la Etapa 11 y la sección 14 de
`docs/fair/PLAN_IMPLEMENTACION_FERIA.md` (D33, D36, D37, D38, D42). Las respuestas del formulario de seguridad de los datos
salen del código de `app/src/main` y del manifiesto combinado del release; si el código cambia, esta lista cambia antes de
la próxima subida. Lo que depende de la política vigente de Play o de datos que todavía no tenemos queda **a verificar**.

## 1. Lo que hace Luis Janco en Play Console (titular, D33)

Nadie del equipo puede hacer estos pasos por él: son de la cuenta de desarrollador (PT-40, tarea T3).

1. Crear la cuenta de desarrollador de Google Play a su nombre y verificar su identidad. Si la plataforma lo permite,
   invitar a Ilse Romero como administradora (D42).
2. Crear la app: nombre «Alerta Cruceña», idioma predeterminado español (Bolivia, o español de Latinoamérica si no está;
   **a verificar**), tipo «App», gratuita.
3. Activar **Play App Signing** y registrar la **clave de subida** (ver «Firma» abajo). Guardar el certificado de subida y
   el de firma de la app: sus SHA-1 van al cliente OAuth Android de Google Cloud (paso 8).
4. Completar «Contenido de la app» con las respuestas de las secciones 3 a 6 de este documento.
5. Cargar la ficha (sección 2) con capturas reales de la app (nunca con datos inventados: usar reportes reales o tomarlas
   cuando haya datos validados).
6. Subir el primer AAB a **Prueba cerrada** y sumar testers (sección 7).
7. Avanzar por etapas: prueba cerrada → prueba abierta → producción (D38), solo cuando se cumplan los requisitos vigentes.
8. En Google Cloud (mismo proyecto del cliente web `ALERTA_GOOGLE_WEB_CLIENT_ID`): crear el cliente OAuth **Android** con
   `com.visordatossig.alerta` y el SHA-1 del **certificado de firma de la app de Play** (y otro con el de la clave de
   subida, para probar el AAB firmado antes de Play). Sin eso, «Ingresá con Google» falla en las copias que instala Play.
9. Pantalla de consentimiento OAuth en modo producción con el dominio `alerta.devhooh.com` verificado (Etapa 11).

## 2. Ficha de Play Store

| Campo | Valor |
|---|---|
| Nombre | Alerta Cruceña |
| Descripción breve | **a verificar** (redacción del equipo, hasta 80 caracteres) |
| Descripción completa | **a verificar** (redacción del equipo; tiene que decir que nada se publica sin validación del equipo y que es de Santa Cruz de la Sierra) |
| Categoría | **a verificar** (propuesta: Mapas y navegación) |
| Correo de contacto | **a verificar** (el mismo del aviso de privacidad) |
| Sitio web | `https://alerta.devhooh.com` |
| Aviso de privacidad | `https://alerta.devhooh.com/privacidad` (borrador sin revisión legal, D36; tiene que estar publicado y con los datos «a verificar» completos antes de enviar a revisión) |
| Condiciones de uso | `https://alerta.devhooh.com/condiciones` |
| Ícono, gráfico de funciones y capturas | **a verificar** (capturas de la app real) |
| Clasificación de contenido | Cuestionario IARC: sin violencia, sin contenido sexual, sin apuestas; la app tiene **contenido generado por usuarios moderado** (reportes con foto y descripción que nadie ve publicados sin validación, y las fotos nunca son públicas). |
| Público objetivo | Mayores de 18 años (la app no está dirigida a menores; **a verificar** con la política de Familias). |
| Anuncios | No contiene anuncios. |
| Compras | No tiene compras. |

## 3. Seguridad de los datos (formulario «Data safety»)

Resumen general:

- **¿Recopila o comparte datos?** Sí, recopila. No **comparte** con terceros: todo va a la API propia
  (`https://api-alerta.devhooh.com`) y al servidor de mapas propio (`https://maps.devhooh.com`). Google interviene como
  proveedor de servicios (inicio de sesión con Google y, en las compilaciones con FCM, Firebase Cloud Messaging), que
  Play no cuenta como «compartir».
- **Cifrado en tránsito:** sí. El release solo permite HTTPS (`src/main/res/xml/network_security_config.xml`).
- **¿Se pueden pedir que se borren los datos?** Sí: «Eliminar mi cuenta» en la app (menú de la cuenta,
  `DELETE /api/cuentas/yo`) y en la web (sección 5).
- **Sin analítica ni publicidad:** no hay SDK de analítica, publicidad ni seguimiento (D37). `checkNoAnalyticsDependencies`
  lo verifica en cada release (README, «Sin analítica»). No hay ID de publicidad.
- **Prácticas de seguridad independientes:** no declaradas (no hubo auditoría externa).

Datos que se recopilan (todos para **funcionalidad de la app**; ninguno para analítica, publicidad ni marketing; ninguno
se vende):

| Categoría de Play | Dato | De dónde sale en el código | ¿Obligatorio? | Retención |
|---|---|---|---|---|
| Información personal → Nombre | Nombre de la cuenta de Google | `POST /api/auth/google` (el servidor lee el ID token) | Sí (sin sesión no se puede reportar) | Hasta eliminar la cuenta |
| Información personal → Dirección de correo | Correo de la cuenta de Google | Igual | Sí | Hasta eliminar la cuenta |
| Información personal → ID de usuario | Identificador de la cuenta de Alerta y de Google (`sub`, nunca se devuelve a la app) | Igual | Sí | Hasta eliminar la cuenta |
| Ubicación → Ubicación precisa (y aproximada) | Punto del reporte (`POST /api/incidentes`), lugares guardados (`/api/lugares`), origen y destino de la ruta (`POST /api/rutas`, OSRM y Photon en maps.devhooh.com), ubicación de la ejecución de cuadrilla | `report/`, `places/`, `route/`, `cuadrilla/` | Reporte: sí (punto por GPS o elegido en el mapa); lugares y GPS: opcionales | Reporte: se conserva (anónimo al eliminar la cuenta). Lugares: hasta borrarlos o eliminar la cuenta. Rutas: solo métricas sin cuenta ni coordenadas exactas (§14.1) |
| Fotos y videos → Fotos | Foto opcional del reporte y de la ejecución de cuadrilla (sin EXIF, achicada en el teléfono) | `report/PhotoProcessor.kt`, `cuadrilla/` | No | 90 días (D19), después se borra |
| Actividad en la app → Otro contenido generado por el usuario | Descripción del reporte (hasta 500 caracteres) y observación de la cuadrilla | `report/`, `cuadrilla/` | No | Con el reporte |
| ID del dispositivo u otros → ID del dispositivo | Token de Firebase Cloud Messaging, **solo si la compilación tiene FCM** | `src/pushFcm`, `POST /api/push/dispositivos` | No (se puede negar el permiso de notificaciones) | Hasta cerrar sesión, eliminar la cuenta o que FCM lo invalide |

No se recopila: información financiera, salud, mensajes, contactos, calendario, audio, archivos ni documentos, historial
web, apps instaladas, búsquedas en la app ni registros de fallos o diagnósticos (la app no tiene SDK de errores; los
registros de errores de la API no guardan datos personales, D32).

Antes de enviar: confirmar que la compilación subida tiene o no `google-services.json` (fila del token FCM).

## 4. Permisos y su justificación

Manifiesto combinado del release (`app/build/intermediates/merged_manifest/release/…`):

| Permiso | Origen | Para qué |
|---|---|---|
| `INTERNET`, `ACCESS_NETWORK_STATE` | App | Hablar con la API y el servidor de mapas; saber si hay red para la cola sin conexión. |
| `ACCESS_FINE_LOCATION`, `ACCESS_COARSE_LOCATION` | App | Ubicación del reporte, origen de la ruta segura y «Usar mi ubicación» en lugares guardados. Se pide al usarlo, solo en primer plano; nunca en segundo plano. |
| `CAMERA` | App | Foto opcional del reporte y de la ejecución de cuadrilla (CameraX). Se pide al tocar «Foto». |
| `POST_NOTIFICATIONS` | `src/pushFcm` (solo con FCM) | Avisos de incidentes cerca de lugares guardados, del cambio de estado de los reportes propios y, para el equipo, reportes y órdenes nuevas. |
| `WAKE_LOCK`, `RECEIVE_BOOT_COMPLETED`, `FOREGROUND_SERVICE` | WorkManager | Reintentar los envíos en cola (reportes, ejecuciones, copia sin conexión del equipo) cuando vuelve la señal o después de reiniciar. La app no inicia servicios en primer plano propios: si Play Console pide declarar tipos de servicio en primer plano, responder que no se usan (**a verificar** en la consola). |
| `ACCESS_WIFI_STATE` | Bibliotecas (MapLibre o Play Services) | Estado de la red; la app no lo usa directamente. |
| `com.visordatossig.alerta.DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION` | AndroidX | Permiso interno de AndroidX para receptores no exportados. |

No hay permisos de ubicación en segundo plano, contactos, almacenamiento, SMS, teléfono ni micrófono: no hace falta el
formulario de permisos sensibles. «Llamar» en el aviso de seguridad usa `ACTION_DIAL` (abre el marcador; no necesita
permiso) y solo con números que la API marca como verificados (P13, V28).

## 5. Eliminación de cuenta

- **En la app:** menú de la cuenta → «Eliminar mi cuenta» → «Sí, eliminar mi cuenta» (`DELETE /api/cuentas/yo`).
- **En la web (enlace para Play):** `https://alerta.devhooh.com/panel` → «Ingresá con Google» → «Eliminar mi cuenta». El
  panel acepta cualquier cuenta (también las ciudadanas) y muestra el botón.
- Qué se borra (backend/docs/cuentas.md): lugares guardados, dispositivos push, suscripciones y avisos enviados; se quitan
  correo, nombre, identificador de Google y roles; se revocan las sesiones. Los reportes se conservan **anónimos** (sin
  cuenta) para el análisis histórico (D19) y sus fotos siguen la retención de 90 días. Esto va en el campo «datos que se
  conservan» del formulario.
- La última persona administradora activa no puede eliminarse (409); la app muestra el mensaje de la API.

## 6. Otras declaraciones de «Contenido de la app»

| Declaración | Respuesta |
|---|---|
| Acceso a la app (revisión) | La app exige iniciar sesión con Google. Dar a Play una cuenta de prueba con rol `Ciudadano` (y, si se quiere mostrar, otra con `Validador`), creada solo para la revisión: **a verificar** quién la crea y cómo se le asignan roles (panel, Administración). |
| Anuncios | No. |
| Aplicación gubernamental | No (**a verificar** si alguna entidad pública participa como titular). |
| Funciones financieras, de salud, VPN, noticias | No. |
| Ubicación en segundo plano | No. |
| ID de publicidad | No se usa (no hay SDK que lo lea). |

## 7. Lanzamiento por etapas (D38, PT-48)

1. **Prueba cerrada.** Primer AAB firmado con la clave de subida. Las cuentas personales nuevas de Play exigen una prueba
   cerrada con una cantidad mínima de testers durante un mínimo de días antes de pedir producción: **ambos números a
   verificar contra la política vigente de Play (P14)**, no se fijan acá. Empezar apenas el modo Ciudadano sea usable
   (plan §13).
2. **Prueba abierta.** Con la API, el panel y el aviso de privacidad ya publicados en los dominios del plan.
3. **Producción.** Con lanzamiento escalonado por porcentaje si la consola lo ofrece; vigilar fallos y ANR en Play Console
   (la app no tiene SDK propio de errores).

Cada subida necesita un `versionCode` mayor (`ALERTA_VERSION_CODE`) y conserva su `mapping.txt` (sección 8).

## 8. Compilación, firma y mapping

- AAB: `./gradlew :app:bundleRelease` → `app/build/outputs/bundle/release/app-release.aab`. Corre `checkAlertaCoreNativeLibs`
  (las tres `.so` de alerta-core) y `checkNoAnalyticsDependencies` antes de armar.
- **Firma:** con `ALERTA_RELEASE_STORE_FILE`, `ALERTA_RELEASE_STORE_PASSWORD`, `ALERTA_RELEASE_KEY_ALIAS` y
  `ALERTA_RELEASE_KEY_PASSWORD` (o las propiedades `alerta.release.*`) el AAB sale firmado con la clave de subida. Sin
  ninguna sale sin firmar. El keystore vive fuera del repositorio (`*.jks` y `*.keystore` están en `.gitignore`); en CI,
  como secreto. Si se pierde la clave de subida, se pide otra a Play (con Play App Signing la clave de firma la guarda
  Google).
- **Versión:** `ALERTA_VERSION_CODE` (entero, sube en cada subida) y `ALERTA_VERSION_NAME`.
- **mapping.txt:** `app/build/outputs/mapping/release/mapping.txt`. Subirlo en Play Console junto a cada AAB para leer
  las trazas de errores (R8 renombra el código). No se versiona.
- Antes de subir: correr las pruebas del dispositivo sobre el código minificado (README, «Compilación minificada»).
