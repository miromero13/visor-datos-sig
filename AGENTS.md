# AGENTS.md — instrucciones para agentes de código

Repositorio de VisorDatosSIG (módulo de agua) y Alerta Cruceña. Leé esto antes de cambiar algo.

## Regla obligatoria: documentar las variables de entorno

**Cada vez que agregues, renombres o quites una variable de entorno, actualizá en el mismo cambio el bloque
```` ```bash ```` de la sección `## Variables de entorno` del README de cada componente que la lee.**

Cuenta como variable de entorno:

- cualquier `Environment.GetEnvironmentVariable`, `os.environ`, `System.getenv`, `std::env::var`, `process.env`;
- una clave de configuración de .NET que se puede dar por entorno (`configuration["Seccion:Clave"]`, `GetSection`,
  `GetValue`, `GetConnectionString`): se documenta en su forma de entorno, `Seccion__Clave`
  (por ejemplo `GoogleAuth__ClientIds__0`, `ConnectionStrings__MigrationDb`);
- una variable `VITE_*` de la web (`import.meta.env`, `src/vite-env.d.ts`, `ARG` del `Dockerfile`);
- una propiedad de Gradle o `BuildConfig` que sale del entorno o de `local.properties` (solo el nombre de la clave);
- una variable o secreto de los workflows de `.github/workflows/` y las que interpola `compose.yaml`.

Formato de cada entrada del bloque:

```bash
# Qué hace. Obligatoria u opcional; por defecto <valor> (o «sin valor por defecto»). Secreto o no es secreto.
export NOMBRE=<valor-o-marcador>
```

- Agrupá con una línea en blanco y un encabezado de comentario (`# --- Base de datos ---`); las de pruebas, aparte.
- Secretos y credenciales solo con marcadores (`<secreto>`, `<ruta-al-archivo>`); nunca un valor real.
- El bloque es la lista completa y manda: si una tabla o un texto del README lo contradice, corregí el texto.
- Una variable del stack de producción va también en el bloque de `README.md` de la raíz; una de CI, también ahí.
- Un componente sin variables igual lleva la sección, con un comentario que lo diga.

READMEs con la sección: `README.md`, `backend/README.md`, `frontend/README.md`, `alerta-crusena/README.md`,
`mobile/README.md`, `analysis/README.md`, `engine/README.md`, `engine/alerta-build/README.md`,
`engine/bindings/dotnet/README.md`, `engine/bindings/android/README.md`, `engine/fixtures/equivalence/README.md` y
`docs/fair/mapas-osm/README.md`.

## Reglas del proyecto

- `map-server/` (`maps.devhooh.com`) se usa tal cual: no se modifica. Sus variables están en `map-server/README.md`.
- El módulo de agua sigue funcionando sin cambios: la app GeoIT (`mobile/`), `/api/mobile/*`, cortes y reconexiones.
- Todo es real: nada de datos de demostración en producción (solo en pruebas y prototipos), ni cifras, contactos o
  números de emergencia inventados; lo que no está confirmado se marca «a verificar».
- Los textos de la interfaz van en voseo cruceño («Reportá», «Indicá»).
- Sin Docker para las pruebas locales: Docker solo en CI (SQL Server real) y en producción. Única excepción: el
  SQL Server de desarrollo de `scripts/dev/sqlserver-local.sh`, para levantar las apps en local (nunca para las pruebas).
- La app Android de Alerta Cruceña vive en `alerta-crusena/` (proyecto Gradle propio); `mobile/` es GeoIT.
- Nunca leas archivos `.env*`, secretos, llaves, `google-services.json` ni los valores de `local.properties`.
  De los scripts de compilación solo podés leer los *nombres* de las claves.

## Dónde está la documentación

| Tema | Lugar |
|---|---|
| Plan de la feria (D1–D43, etapas, criterios de aceptación) | `docs/fair/PLAN_IMPLEMENTACION_FERIA.md` |
| Avance de la implementación | `docs/fair/AVANCE_IMPLEMENTACION.md` |
| Tareas y bitácora de Alerta Cruceña | `odd/tasks/alerta-crucena.md` |
| API: seguridad, cuentas, ruteo, incidentes, notificaciones, contenedor | `backend/docs/` |
| Web | `frontend/README.md`, `frontend/docs/` |
| Motor Rust y enlaces | `engine/README.md` y los README de cada subcarpeta |
| Apps Android | `alerta-crusena/README.md`, `mobile/README.md` |
| Análisis espacial y teledetección | `analysis/README.md` |
| Scripts SQL | `ScriptDatabase/` |
| Diseño y arquitectura | `design/`, `docs/` |

## Cómo correr las pruebas en local (sin Docker)

| Componente | Comando |
|---|---|
| Motor Rust | `cd engine && cargo test` |
| Biblioteca nativa para la API | `cd engine && cargo build --release -p alerta-ffi` (antes de las pruebas del backend) |
| Backend | `dotnet test backend/VisorDatosSig.Api.Tests` (las pruebas con SQL Server se saltan; corren en CI) |
| Web | `cd frontend && npm ci && npm run wasm && npx vitest run && npm run build` |
| App Alerta | `cd alerta-crusena && ./gradlew :app:testDebugUnitTest` (JDK 17) |
| App GeoIT | `cd mobile && ./gradlew :app:testDebugUnitTest` (JDK 17) |
| Análisis | `cd analysis && .venv/bin/python -m pytest -q` |

Docker se usa solo en CI (SQL Server real) y en producción.
