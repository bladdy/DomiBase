# Panel minimalista y superficie vigente

## Estado

Decisión validada el 2026-11-18. Este documento sustituye a `admin-panel-plan.md` como fuente de verdad del panel. Los informes de fases anteriores quedan como registro histórico: describen capacidades que ya no deben aparecer en navegación, exports activos ni documentación de uso.

> **Actualización 2026-12-09.** El panel incorpora **Autenticación por proyecto**
> (usuarios, sesiones, roles/permisos, configuración y auditoría) con su propio flag
> `DOMIBASE_ENABLE_AUTH` (por defecto `true`), además de las pestañas **SQL** y
> **Base de datos** (catálogo PostgreSQL, migraciones y backups), que están soportadas y
> siempre mapeadas. `DOMIBASE_ENABLE_LEGACY_MODULES` solo gobierna Functions,
> Realtime, Extensiones y Auditoría global. Detalle en `scope-matrix.md` y
> `auth-06-admin.md`.
>
> **Actualización 2026-12-10.** Storage pasa a superficie soportada con la pestaña
> **Almacenamiento** (buckets y objetos vía Control API) y su propio flag
> `DOMIBASE_ENABLE_STORAGE` (por defecto apagado; exige `STORAGE_SIGNING_KEY` fuerte).
> El SDK lo expone como `db.storage` desde `0.2.0`.

## Objetivo

Reducir DomiBase a una herramienta privada y comprensible:

`Login → Proyectos → PostgreSQL → Tablas/campos/registros → Autenticación → SQL/Catálogo → Almacenamiento → Conexión → SDK`

Se conservan Control Plane, Runtime Plane, provisioning, RLS y el SDK funcional. No se reescribe la arquitectura.

## Decisiones cerradas

1. **Login:** `POST /admin/v1/login` con `DOMIBASE_ADMIN_USERNAME` / `DOMIBASE_ADMIN_PASSWORD`. Devuelve una sesión `dbsess_` HMAC-SHA-256 con caducidad configurable. Rate limit `admin-login` de 10 intentos/minuto/IP. La sesión se guarda solo en `sessionStorage`.
2. **Token de servicio:** `DOMIBASE_ADMIN_TOKEN` sigue existiendo para automatizaciones y tests, pero el panel no lo usa ni lo solicita.
3. **Navegación global:** solo Proyectos (crear, abrir, editar cupo, eliminar).
4. **Navegación de proyecto:** Resumen, Table Editor, Autenticación, SQL, Base de datos, Conexión, Almacenamiento y Volver a proyectos.
5. **Table Editor:** usa la Control API para DDL tipado y para escrituras de filas; nunca expone la API key pública al navegador ni acepta SQL libre. Las políticas RLS se limitan a `anon_select` / `anon_insert` con expresión fija `true`.
6. **Conexión:** muestra URL de la API, clave pública, metadatos PostgreSQL no secretos, configuración JSON y ejemplo del SDK. La clave completa se muestra solo al crearla o rotarla.
7. **SDK:** el código de Auth/Realtime/Functions permanece en el repositorio por razones históricas, pero no está en `src/index.ts` ni en la documentación soportada. Storage sí forma parte de la superficie pública (`db.storage`) desde `0.2.0`.
8. **Borrado:** tablas, columnas y proyectos requieren confirmación; el borrado de proyecto exige además escribir el slug exacto.
9. **Tipos PostgreSQL:** allowlist ampliada con enteros, `bigint`, `bytea`, `inet`, `interval`, etc.; `IDENTITY` solo sobre tipos enteros y sin `DEFAULT`.

## Aplicación en el host (2026-12-07)

Ocultar la UI no era suficiente: el host seguía registrando las rutas retiradas. Ahora la
superficie se aplica en el servidor:

- `DOMIBASE_ENABLE_LEGACY_MODULES=false` por defecto.
- Con el flag apagado, Functions, Realtime, Extensiones y Auditoría global **no se
  mapean** y responden `404`.
- Storage tiene su propio flag `DOMIBASE_ENABLE_STORAGE` (apagado por defecto): mapea los
  buckets/objetos de la Control Plane y `/storage/v1`. Con el flag activo, una
  `STORAGE_SIGNING_KEY` ausente o placeholder impide arrancar. La pestaña del panel
  muestra un aviso accionable cuando el servidor lo tiene apagado (404).
- Auth tiene su propio flag `DOMIBASE_ENABLE_AUTH` (por defecto `true`): mapea
  `/auth/v1` y `/api/v1/projects/{id}/auth/...`. Con `false` responden `404` y el esquema
  `auth` ya provisionado se conserva.
- El provisioning crea/actualiza el esquema `auth` (idempotente, v2) y los roles `anon` y
  `authenticated`, que son destino de políticas RLS.
- SQL, migraciones, backups, catálogo PostgreSQL y edición de datos están soportados y se
  mapean siempre.
- Los tests de las capacidades retiradas están marcados `[Trait("Category", "Legacy")]` y
  corren en una pasada separada con el flag activo.

Detalle y comandos: `docs/implementation/scope-matrix.md` y `docs/development/local-setup.md`.

## Contratos usados por el panel

### Login y sesión

- `POST /admin/v1/login` → `{ token, expiresAt }`.
- Cabecera `X-DomiBase-Admin-Token` para todas las rutas `/api/v1`.
- El navegador usa rutas relativas: Vite proxya `/admin` y `/api` a la API (`CONTROL_API_TARGET`). Sin el proxy `/admin`, el login caería en el servidor del panel en `:5190`.
- `ControlClient.login`, `ControlClient.setToken`, `clearSessionToken`, `writeSessionToken`.

### Proyectos

- `GET /api/v1/projects`, `GET /api/v1/projects/{id}`.
- `POST /api/v1/projects`, `POST /api/v1/projects/{id}/provision` (reintento).
- `PATCH /api/v1/projects/{id}/rate-limit` (cupo efectivo).
- `DELETE /api/v1/projects/{id}` con `X-DomiBase-Confirm-Delete: delete` y `{ confirmSlug }` en el cuerpo.

### Esquema y datos

- `GET /api/v1/projects/{id}/schema/tables`
- `GET /api/v1/projects/{id}/schema/tables/{table}/columns`
- `POST|DELETE /api/v1/projects/{id}/schema/tables[/{table}]`
- `POST|DELETE /api/v1/projects/{id}/schema/tables/{table}/columns[/{column}]`
- `GET|POST|PATCH|DELETE /api/v1/projects/{id}/schema/tables/{table}/policies`
- `POST|PATCH|DELETE /api/v1/projects/{id}/data/tables/{table}/rows`

Las filtros de escritura viajan como `f=columna.operador.valor`, acotados y validados en servidor. El panel no envía `role`, `database`, SQL ni `apikey`.

La vista previa `GET .../data/tables/{table}/rows` devuelve `{ role, columns, rows, rowCount, total, truncated }`. `total` es el `COUNT(*)` exacto con los mismos filtros, rol `anon` y RLS que la página (se calcula en la misma transacción), y `truncated` indica que existen más filas tras la página (`offset + rowCount < total`). Así el Table Editor muestra «página X de Y» sin depender de que la última página venga llena.

### Claves y conexión

- `GET|POST /api/v1/projects/{id}/keys`
- `DELETE /api/v1/projects/{id}/keys/{keyId}`
- `POST /api/v1/projects/{id}/keys/{keyId}/rotate`

`ControlClient.apiUrl` deriva la URL pública sin credenciales.

## Archivos implicados

```
frontend/admin/src/App.tsx                       sesión, proyectos y cambio de sección
frontend/admin/src/components/TabRail.tsx        tres secciones + volver
frontend/admin/src/components/ProjectsSection.tsx
frontend/admin/src/components/ProjectOverviewSection.tsx
frontend/admin/src/components/TableEditorSection.tsx
frontend/admin/src/components/ConnectionSection.tsx
frontend/admin/src/components/LoginGate.tsx
frontend/admin/src/lib/control-client.ts         HTTP, tipos y errores
frontend/admin/src/styles.css                    estilos de consola
packages/client/src/index.ts                     superficie pública recortada
examples/astro-example/src/lib/domibase.ts       tipos demo locales
```

Backend añadido para el editor:

- `ColumnDefinition.Identity`, validación de `IDENTITY` y allowlist ampliada.
- `SchemaColumn`, `IProjectCatalogReader.ListColumnsAsync`, `ProjectCatalogReader.ColumnsSql`.
- `GET .../columns` y `SchemaColumnResponse`.
- `DataEditorService` y `DataEditorControlEndpoints` para `POST`/`PATCH`/`DELETE` de filas.

## Verificación automática

Última pasada de la superficie soportada (**2026-12-10**):

| Comando | Resultado |
| --- | --- |
| `dotnet test backend/tests/DomiBase.UnitTests` | 332 passed |
| `dotnet test backend/tests/DomiBase.IntegrationTests --filter "Category!=Legacy"` | 109 passed, 1 failed preexistente (`SecretKeyringRotationTests`; en HEAD ni compila por un typo corregido sin commitear) |
| `dotnet test backend/tests/DomiBase.SecurityTests --filter "Category!=Legacy"` | 20 passed |
| `npm test --prefix frontend/admin` | 79 passed (incluye cabeceras anti-framing) |
| `npm run check --prefix frontend/admin` | sin errores |
| `npm run build --prefix frontend/admin` | build con CSP |
| `npm test --prefix packages/client` | 64 passed |
| `npm run check --prefix examples/astro-example` | sin errores (reparado el `domibase.ts` duplicado y el `catch` repetido) |
| `npm run build --prefix examples/astro-example` | build SSR `standalone` correcto |

Los tests de las capacidades retiradas siguen ejecutándose en una pasada separada con
`DOMIBASE_ENABLE_LEGACY_MODULES=true`; sus cifras no forman parte de esta tabla (Functions
y Realtime acumulan fallos preexistentes: sus endpoints nunca se mapearon en el host).
Los de Storage forman parte de la superficie soportada (su fixture activa
`DOMIBASE_ENABLE_STORAGE=true`) y ya están incluidos en las cifras de integración.

Verificación E2E de Storage (2026-12-10, API nueva en `:5081` + PostgreSQL real, sin
tocar el stack Docker en `:5080/:5190`): login → proyecto `aislamiento-demo` → crear
bucket privado → subir objeto → listar → descargar idéntico → URL firmada → borrar
objeto (404) → borrar bucket. Panel en Vite (`:5199`) sirviendo y proxificando a la API
nueva. El clicado en navegador contra el stack Docker requiere reconstruir las imágenes
`domibase-api`/`domibase-admin` con estos cambios.

## Cabeceras y despliegue

El panel emite `frame-ancestors 'none'`, `X-Frame-Options: DENY`,
`X-Content-Type-Options: nosniff` y `Referrer-Policy: no-referrer` como cabeceras HTTP
reales desde `vite dev` y `vite preview` (el comando del contenedor). La verificación con
`curl -sSI` y el bloque equivalente para el proxy de producción están en
`docs/implementation/master-keys-runbook.md` §9. Los secretos maestros, su rotación,
respaldo y recuperación están en el mismo runbook.

## Verificación E2E

Ver `docs/implementation/admin-minimal-e2e.md` para el registro ejecutable del flujo completo.
