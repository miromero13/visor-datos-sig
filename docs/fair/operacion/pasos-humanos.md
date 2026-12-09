# Pasos que solo puede hacer una persona

Lista de la Etapa 11 que no se resuelve con código. Cada ítem dice qué destraba. Nada de esto se completa con
valores inventados: lo que no esté confirmado se deja vacío y la aplicación lo informa (S5, S11).

## Cuentas externas (PT-40, D33: titular Luis Janco, Ilse Romero como administradora donde se pueda)

- [ ] **Google Cloud**: proyecto, pantalla de consentimiento en modo producción con dominio verificado
      (`alerta.devhooh.com`) y enlace al aviso de privacidad; cliente OAuth **web** (orígenes JavaScript
      `https://alerta.devhooh.com` y `https://sig.devhooh.com`) y cliente **Android** (paquete y SHA-1 del
      certificado de firma de Play). Destraba `GoogleAuth__ClientIds`, `VITE_GOOGLE_CLIENT_ID` y la primera
      administradora.
- [ ] **Firebase**: proyecto vinculado, app Android registrada (`google-services.json` fuera del repositorio) y
      cuenta de servicio con permiso de FCM. Destraba `Fcm__ProjectId`, `Fcm__CredentialsFile` (paso 7 del
      [runbook](despliegue.md)) y los push.
- [ ] **Google Play Console**: cuenta de desarrollador, ficha, formulario de seguridad de los datos (sin analítica
      de terceros, D37), enlace de eliminación de cuenta, lanzamiento por etapas (D38). Cantidad de testers y
      duración de la prueba cerrada: **a verificar** contra la política vigente (P14).
- [ ] **Copernicus** (Data Space): cuenta para las descargas de Sentinel de `analysis/`.

## Configuración de producción

- [ ] Registros DNS de `alerta.devhooh.com` y `api-alerta.devhooh.com` y dominios en Coolify ([runbook](despliegue.md), paso 1).
- [ ] Primera cuenta administradora: `ADMIN_EMAIL` y `ADMIN_PASSWORD` en Coolify; cambiar la contraseña al primer
      ingreso y borrar la variable ([runbook](despliegue.md), paso 8): **a definir** quién.
- [ ] Correos de Google de otras administradoras para `AlertaCrucena__AdministradoresIniciales` (opcional): **a definir**.
- [ ] Decidir la URL de API del bundle web (`VITE_API_BASE_URL`: `api-sig` actual o `api-alerta`): **a definir**.
- [ ] Base existente: respaldo probado antes del primer redeploy; `init` aplica solo los scripts 11–21 que falten
      ([runbook](despliegue.md), paso 3.4). Si conserva las cuentas precargadas `admin`, `Juan` o `Pedro`,
      desactivarlas (`ScriptDatabase/03_Crear_Usuario.md`).
- [ ] Umbral de accesibilidad con su fuente (`Analisis__UmbralMinutos`, `Analisis__UmbralJustificacion`): **a definir**.
- [ ] Umbrales de alerta de lluvia (sembrados en NULL; una administradora los carga con fuente obligatoria por
      `PUT /api/admin/clima/umbrales`, `backend/docs/alerta-lluvia.md`): **a definir** con eventos históricos.
      Mientras tanto la alerta pública dice `SinUmbralCalibrado`.
- [ ] Factor y radio de la penalización de drenaje (PT-51): los carga una administradora; **a definir** con fuente.
- [ ] Firma de la app Android con claves fuera del repositorio (T32).

## Datos a verificar (pendientes del plan, §2.2)

- [ ] **P7**: fecha del extracto con que se construyó OSRM en `maps.devhooh.com` (log de `osrm-prepare` o volumen
      `osrm-data`, sin tocar el servidor de mapas). La usa `alerta-build --osrm-snapshot`.
- [ ] **P12**: entidad responsable y canal oficial de cada tipo de incidente. Hasta confirmarlos, el catálogo deja
      vacías las entidades responsables.
- [ ] **P13**: números de emergencia de la categoría Riesgo, con fuente oficial, antes de publicar.
- [ ] **P2**: publicar el aviso de privacidad y las condiciones de uso (borradores de `docs/fair/legal/`, sin
      revisión legal, D36) en `alerta.devhooh.com`.
- [ ] **P9**: condiciones de uso de Open-Meteo para un servicio público.
- [ ] Revisión de la matriz AHP de susceptibilidad y de la población contra el Censo 2024.

## Publicación de datos

- [ ] **Capas Sentinel (E10)**: subir los PMTiles de `analysis/out/` al servidor de mapas con
      `map-server/scripts/upload-data.sh` (primero `--dry-run`; **nunca** `--delete`). Usuario y servidor:
      **a verificar** (`analysis/README.md`, «Publicación»).
- [ ] Grafo, servicios, población y susceptibilidad en SQL de producción ([runbook](despliegue.md), pasos 5 y 6).

## Operación

- [ ] Destino del respaldo fuera del servidor, retención y frecuencia de la prueba de restauración
      ([respaldos.md](respaldos.md)): **a definir**.
- [ ] Primera prueba de restauración registrada.
- [ ] Herramienta de monitoreo y canal de alertas ([monitoreo.md](monitoreo.md)): **a definir**.
- [ ] CI: GitHub Actions está bloqueado por facturación de GitHub; hasta destrabarlo, las pruebas de SQL Server
      real y la compilación de las imágenes Docker no se verificaron nunca.
