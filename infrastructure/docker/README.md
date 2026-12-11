# Imagen de la API — `infrastructure/docker/Dockerfile`

Estado: **construida localmente para pruebas, no publicada**. El `docker compose` de la raíz puede levantar el stack completo (PostgreSQL, API y panel) en loopback, o solo PostgreSQL si la API y el panel se ejecutan en Windows (`dotnet run`, `npm run dev`, `npm test`). Este directorio contiene el artefacto de empaquetado para el despliegue futuro (`bladdy34/domibase-api:0.1.0`).

## Diseño

- **Multi-stage:** `mcr.microsoft.com/dotnet/sdk:10.0-noble` para compilar y `mcr.microsoft.com/dotnet/aspnet:10.0-noble` para ejecutar, ambos **fijados por digest** (Ubuntu 24.04 LTS, coherente con el destino Ubuntu). Nota: en .NET 10 ya no existen los tags `bookworm-slim` ni `trixie-slim`.
- **Cache de restore:** primero se copian los `.csproj` y se ejecuta `dotnet restore`; el código se copia después.
- **Publicación Release** con `--no-restore`, `UseAppHost=false` y sin símbolos de depuración.
- **Usuario no root:** usuario `app` (UID 1654) incluido en las imágenes oficiales de .NET.
- **Healthcheck HTTP** sobre `GET /health` (liveness, no depende de PostgreSQL). La sonda de readiness es `GET /health/ready`.
- **Puerto interno `8080`** (`ASPNETCORE_URLS=http://+:8080`). El proxy externo (Nginx Proxy Manager) terminará TLS en el despliegue.
- **`ASPNETCORE_ENVIRONMENT` no se fija en la imagen** (Production por defecto); OpenAPI solo se publica en Development.
- El `HEALTHCHECK` instala `curl` solo en la etapa de runtime y elimina los índices de `apt`.

## Contexto de build y `.dockerignore`

El contexto de build debe ser la **raíz del repositorio**. El `.dockerignore` raíz excluye `.git`, `bin/`, `obj/`, `node_modules/`, `dist/`, `docs/`, `examples/`, `frontend/`, `packages/`, `infrastructure/` y `backend/tests/`, además de todos los archivos `.env`.

Por tanto, la imagen solo recibe el código de `backend/src` necesario para compilar; no recibe secretos, tests, SDK, ejemplo Astro ni este propio directorio.

## Configuración requerida en runtime

Ningún secreto se incluye en la imagen. El contenedor debe recibir, como variables de entorno (o por el gestor de secretos del despliegue):

| Variable | Obligatoria | Notas |
|---|---|---|
| `CONTROL_DB_CONNECTION_STRING` | Sí | Solo metadatos de `domibase_control`. |
| `PROVISIONING_DB_CONNECTION_STRING` | Sí | Solo provisioning; credencial administrativa restringida. |
| `DOMIBASE_ADMIN_TOKEN` | Sí | Mínimo 16 caracteres; servicios y tests, no el panel. |
| `DOMIBASE_ADMIN_USERNAME` / `DOMIBASE_ADMIN_PASSWORD` | Sí | Login del propietario; contraseña mínimo 12 caracteres. |
| `DOMIBASE_ADMIN_SESSION_SECRET` | Sí | Mínimo 32 caracteres; firma las sesiones `dbsess_`. |
| `DOMIBASE_API_KEY_PEPPERS` | Una de las dos | Keyring; el primero firma las claves nuevas. |
| `DOMIBASE_API_KEY_PEPPER` | Una de las dos | Pepper histórico retirado; solo verifica claves antiguas. |
| `DOMIBASE_SECRETS_KEYS` | Una de las dos | Keyring AES-256 (`id:base64`); el primero cifra. |
| `DOMIBASE_SECRETS_KEY` | Una de las dos | Clave AES histórica para valores `v1`. |
| `RUNTIME_DB_HOST` / `RUNTIME_DB_PORT` | No | Host/puerto de PostgreSQL en la red de despliegue. |
| `RUNTIME_DB_SSL_MODE` | No | Endurecer en despliegue (no `Prefer`). |
| `RUNTIME_RATE_LIMIT_PERMITS`, `RUNTIME_RATE_LIMIT_WINDOW_SECONDS` | No | Límites del Runtime. |
| `DOMIBASE_CORS_ORIGINS` | No | Orígenes separados por comas; CORS no es autorización. |
| `DOMIBASE_ENABLE_AUTH` | No | `true` por defecto: `/auth/v1` y admin Auth por proyecto. |
| `DOMIBASE_ENABLE_STORAGE` | No | `false` por defecto: buckets/objetos (Control, Runtime y ruta pública por slug) no se mapean. Al activarlo, `STORAGE_SIGNING_KEY` debe ser un secreto fuerte real. |
| `STORAGE_SIGNING_KEY` | Sí si Storage está activo | Firma las URLs firmadas. Si falta o es un placeholder, la API no arranca con Storage activado. |
| `STORAGE_ROOT` / `STORAGE_MAX_OBJECT_SIZE_BYTES` | No | Raíz de archivos en el contenedor (el Compose local usa el volumen `domibase_storage` en `/app/storage`) y límite por objeto (10 MB por defecto). |
| `DOMIBASE_ENABLE_LEGACY_MODULES` | No | `false` por defecto: Functions, Realtime, Extensiones y Auditoría global no se mapean. Ver `docs/implementation/scope-matrix.md`. |
| `ASPNETCORE_URLS` | No | Ya definida como `http://+:8080`. |

Generación, rotación con solapamiento, respaldo y recuperación de los secretos maestros:
`docs/implementation/master-keys-runbook.md`.

La API carga `.env` **solo en desarrollo**; en el contenedor se deben usar variables de entorno reales, no un archivo `.env` montado con secretos. En el stack local, Compose usa `env_file: .env`, sobrescribe las cadenas de conexión y `RUNTIME_DB_HOST` para apuntar a `postgres:5432` dentro de `domibase_net`, pasa `DOMIBASE_ENABLE_STORAGE` (defecto `false`) y monta el volumen `domibase_storage` en `STORAGE_ROOT=/app/storage`.

## Construcción y publicación

La imagen local `domibase-api:local` se construye con `docker compose build`. La publicación de `bladdy34/domibase-api:0.1.0` **sigue sin autorizarse** y no se ha hecho `docker push`.

```powershell
# Solo con autorización explícita:
# docker build -f infrastructure/docker/Dockerfile -t bladdy34/domibase-api:0.1.0 .
# docker push bladdy34/domibase-api:0.1.0
```

Validación estática ya ejecutada (no construye la imagen):

```powershell
docker buildx build --check -f infrastructure/docker/Dockerfile .
```

Las imágenes base están fijadas por digest; antes de una actualización deliberada se revisarán los nuevos digests y se repetirá este check.

## Pendientes de despliegue

- Inventario del homelab (contenedores, redes, puertos, volúmenes) antes de desplegar.
- Reducir la credencial de provisioning a `CREATEDB`/`CREATEROLE` + acceso a `domibase_control` (en local es superuser).
- Gestionar y respaldar los keyrings (`DOMIBASE_API_KEY_PEPPERS`, `DOMIBASE_SECRETS_KEYS`): la rotación está implementada; el procedimiento operativo y la ubicación del respaldo están en `docs/implementation/master-keys-runbook.md`.
- Configurar `RUNTIME_DB_SSL_MODE` y TLS en el proxy externo.
- Añadir las cabeceras anti-framing del panel en el proxy si sirve el build como estático (runbook §9).
- Límites de memoria/CPU solo después de medir.
