# DomiBase

Herramienta backend privada, administrada por un único propietario, con APIs y SDK TypeScript propios. Construida con ASP.NET Core 10 y PostgreSQL 18.

## Flujo operativo

`Login → Proyectos → PostgreSQL → Tablas/campos/registros → Autenticación → SQL/Catálogo → Almacenamiento → Conexión → SDK`

El panel (`frontend/admin`) tiene intencionalmente una superficie mínima:

- **Proyectos:** crear, abrir, editar el cupo de Runtime y eliminar con confirmación por slug.
- **Dentro de un proyecto:** **Resumen**, **Table Editor**, **Autenticación**, **SQL**, **Base de datos**, **Conexión**, **Almacenamiento** y **Volver a proyectos**.
- Realtime, Functions, Extensiones y Auditoría global no tienen pestaña: su código se conserva **desactivado por defecto** tras `DOMIBASE_ENABLE_LEGACY_MODULES=false` (rutas no mapeadas, 404). Storage se activa con su propio flag `DOMIBASE_ENABLE_STORAGE=true`.

Detalle de decisiones, endpoints y verificación: `docs/implementation/admin-minimal-scope.md`.

## Tecnologías

- ASP.NET Core 10 / C# — un único host con áreas lógicas **Control Plane** y **Runtime Plane**.
- PostgreSQL 18 (imagen fija `postgres:18-alpine`), un servidor compartido y una base independiente por proyecto.
- Npgsql + EF Core para metadatos de control; Npgsql directo para el Runtime.
- SDK TypeScript propio: `@domibase/client` (npm `0.3.1`, tag `latest`; ver `docs/sdk/api-contract.md`).
- React + Vite + TypeScript en `frontend/admin`.
- Astro 7 SSR en `examples/astro-example`.

## Arquitectura

- **Control Plane:** login del propietario, proyectos, provisioning, API keys, esquema/RLS tipados, administración de Auth por proyecto, buckets y objetos de Storage, y metadatos. Endpoints privados bajo `/api/v1` y `/admin/v1`. Nunca accesible con una clave pública.
- **Runtime Plane:** API pública de datos (`/rest/v1`, `/auth/v1` y `/storage/v1`, incluida la lectura pública por slug `GET /{slug}/storage/v1/…` solo para buckets públicos), resuelta server-side por API key, con GRANT/RLS reales, SQL parametrizado y errores normalizados. No expone administración.
- Ambas áreas comparten proceso pero separan servicios, autenticación y conexiones; la extracción futura no requiere rediseñar contratos.
- Dos modos locales: stack completo en Docker (PostgreSQL + API + panel) o solo PostgreSQL en Docker con API/panel en Windows. Ambos publican únicamente en loopback.

## Arranque local

```powershell
# Stack completo en Docker (imágenes locales, sin publicar)
docker compose up -d --build
# API: http://127.0.0.1:5080 · Panel: http://127.0.0.1:5190

# Alternativa: solo PostgreSQL en Docker y API/panel en Windows
docker compose up -d postgres
dotnet run --project backend/src/DomiBase.Api
cd frontend/admin; cmd /c npm run dev
```

El panel usa usuario/contraseña de `DOMIBASE_ADMIN_USERNAME` / `DOMIBASE_ADMIN_PASSWORD` y guarda la sesión `dbsess_` firmada solo en `sessionStorage`. `DOMIBASE_ADMIN_TOKEN` queda reservado a servicios y tests. Copia `.env.example` a `.env` y genera valores reales fuera de Git.

## Estado verificado

- Backend: **332 unitarios** en verde, **20 de seguridad** en verde y **109/110 de integración** en verde contra PostgreSQL real (`Category!=Legacy`); el único fallo es preexistente y ajeno a Storage (`SecretKeyringRotationTests`: en HEAD ni compila por un typo corregido sin commitear en el working tree). Los tests de las capacidades retiradas corren aparte con `DOMIBASE_ENABLE_LEGACY_MODULES=true` (Functions/Realtime siguen con fallos preexistentes: sus rutas nunca se mapearon). Comandos en `docs/development/local-setup.md`.
- SDK: **64 tests** en verde; exports activos: `createClient` (datos + `db.storage` con upload/download/list/move/remove/URL firmada), tipos, `QueryBuilder` y `DomiBaseError`.
- Panel: **79 tests** en verde, `tsc --noEmit` limpio y build con CSP y cabeceras anti-framing (`vite dev`/`vite preview`).
- Ejemplo Astro: `astro check` sin errores y build SSR `standalone` correcto; incluye ejemplos de Storage (`/storage`: upload/download/list/move/remove/URLs firmadas) y de tienda (`/tienda`: catálogo, detalle con galería y carga de productos).
- CI: GitHub Actions (`.github/workflows/ci.yml`) con PostgreSQL real para backend y jobs separados para SDK, panel y ejemplo Astro; no publica imágenes ni despliega.
- Criterio E2E: crear `paneles-solares`, provisionar su base, crear `contactos`, insertar y leer un contacto con el SDK, y demostrar aislamiento/RLS. En Storage: crear un bucket, subir y mover un objeto, y leerlo por URL directa/firmada demostrando que lo privado sin permiso responde 403/404. Registro en `docs/implementation/admin-minimal-e2e.md`.
- Con el flag legacy apagado, `/functions/v1`, `/realtime/v1` y los grupos administrativos retirados responden 404 (`LegacySurfaceTests`). Auth tiene su propio flag `DOMIBASE_ENABLE_AUTH` (`true` por defecto); con él activo el provisioning crea el esquema `auth`. Storage tiene el suyo, `DOMIBASE_ENABLE_STORAGE` (apagado por defecto); al activarlo exige una `STORAGE_SIGNING_KEY` fuerte real. Existe además la ruta pública por slug `GET /{slug}/storage/v1/{bucket}/{path}` (solo lectura, solo buckets públicos, sin apikey; en privados responde 404).
- Captura de pantalla de la sesión de login: `.impeccable/review/login-page.png` — registrada en la revisión del panel administrativo.

## Principio

Implementación propia. Sin `@supabase/supabase-js`, GoTrue ni PostgREST. Sin billing, planes, organizaciones ni registro de clientes.

## Documentación

- `AGENTS.md` — decisiones y reglas para agentes de desarrollo.
- `PRODUCT.md` — superficie y principios del producto.
- `docs/architecture/` — arquitectura, contrato REST y seguridad.
- `docs/implementation/admin-minimal-scope.md` — estado vigente del panel minimalista.
- `docs/implementation/scope-matrix.md` — qué está soportado, qué queda latente tras el flag y qué es histórico.
- `docs/implementation/master-keys-runbook.md` — secretos maestros, rotación, respaldo, recuperación y cierre de despliegue.
- `docs/implementation/` — roadmap e informes históricos por fase.
- `docs/sdk/api-contract.md` — contrato soportado del SDK.
- `frontend/admin/README.md` — uso del panel.
- `examples/astro-example/` — ejemplo SSR con el SDK propio.
