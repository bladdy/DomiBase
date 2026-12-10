# DomiBase

Herramienta backend privada, administrada por un único propietario, con APIs y SDK TypeScript propios. Construida con ASP.NET Core 10 y PostgreSQL 18.

## Flujo operativo

`Login → Proyectos → PostgreSQL → Tablas/campos/registros → Conexión → SDK`

El panel (`frontend/admin`) tiene intencionalmente una superficie mínima:

- **Proyectos:** crear, abrir, editar el cupo de Runtime y eliminar con confirmación por slug.
- **Dentro de un proyecto:** **Resumen**, **Table Editor** y **Conexión**, más **Volver a proyectos**.
- No hay pestañas de Auth de usuarios finales, Storage, Realtime, Functions, SQL Editor, Migraciones, Extensiones, Backups ni Auditoría. Su código backend/shared se conserva pero está **desactivado por defecto**: con `DOMIBASE_ENABLE_LEGACY_MODULES=false` sus rutas no se mapean y responden 404. No forma parte de la interfaz ni del SDK soportado.

Detalle de decisiones, endpoints y verificación: `docs/implementation/admin-minimal-scope.md`.

## Tecnologías

- ASP.NET Core 10 / C# — un único host con áreas lógicas **Control Plane** y **Runtime Plane**.
- PostgreSQL 18 (imagen fija `postgres:18-alpine`), un servidor compartido y una base independiente por proyecto.
- Npgsql + EF Core para metadatos de control; Npgsql directo para el Runtime.
- SDK TypeScript propio: `@domibase/client` (npm `0.1.3`, tag `latest`; ver `docs/sdk/api-contract.md`).
- React + Vite + TypeScript en `frontend/admin`.
- Astro 7 SSR en `examples/astro-example`.

## Arquitectura

- **Control Plane:** login del propietario, proyectos, provisioning, API keys, esquema/RLS tipados y metadatos. Endpoints privados bajo `/api/v1` y `/admin/v1`. Nunca accesible con una clave pública.
- **Runtime Plane:** API pública de datos `/rest/v1`, resuelta server-side por API key, con GRANT/RLS reales, SQL parametrizado y errores normalizados. No expone administración.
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

- Backend: **423 tests** en verde en la superficie soportada (321 unitarios, 82 de integración contra PostgreSQL real y 20 de seguridad; integración y seguridad con `--filter "Category!=Legacy"`). Los tests de las capacidades retiradas corren aparte con `DOMIBASE_ENABLE_LEGACY_MODULES=true`. Comandos en `docs/development/local-setup.md`.
- SDK: **50 tests** en verde; exports activos limitados a `createClient`, tipos, `QueryBuilder` y `DomiBaseError`.
- Panel: **76 tests** en verde, `tsc --noEmit` limpio y build con CSP y cabeceras anti-framing (`vite dev`/`vite preview`).
- Ejemplo Astro: `astro check` sin errores y build SSR `standalone` correcto (corregida la duplicación de declaraciones y un `catch` repetido que rompían la compilación).
- CI: GitHub Actions (`.github/workflows/ci.yml`) con PostgreSQL real para backend y jobs separados para SDK, panel y ejemplo Astro; no publica imágenes ni despliega.
- Criterio E2E: crear `paneles-solares`, provisionar su base, crear `contactos`, insertar y leer un contacto con el SDK, y demostrar aislamiento/RLS. Registro en `docs/implementation/admin-minimal-e2e.md`.
- Con el flag legacy apagado, `/storage/v1`, `/functions/v1`, `/realtime/v1` y los grupos administrativos retirados responden 404 (`LegacySurfaceTests`). Auth tiene su propio flag `DOMIBASE_ENABLE_AUTH` (`true` por defecto); con él activo el provisioning crea el esquema `auth`.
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
