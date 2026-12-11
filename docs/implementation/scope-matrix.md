# Matriz de superficie: soportado, latente e histórico

**Vigente desde:** 2026-12-10 (Storage promovido a soportado con flag propio)
**Fuente de las decisiones:** `PRODUCT.md`, `docs/implementation/admin-minimal-scope.md`
y `docs/implementation/auth-06-admin.md`.

El producto soportado es el flujo mínimo **más Auth por proyecto, editor SQL, catálogo
PostgreSQL y Almacenamiento**:

`Login → Proyectos → PostgreSQL → Tablas/campos/registros → Autenticación → SQL/Catálogo → Almacenamiento → Conexión → SDK`

Auth y Storage tienen cada uno su **propio** interruptor; el resto de capacidades
retiradas comparte el flag legacy:

```dotenv
DOMIBASE_ENABLE_AUTH=true               # valor por defecto
DOMIBASE_ENABLE_STORAGE=false           # valor por defecto (opt-in)
DOMIBASE_ENABLE_LEGACY_MODULES=false    # valor por defecto
```

- `DOMIBASE_ENABLE_AUTH=false`: `/auth/v1` y `/api/v1/projects/{id}/auth/...` **no se
  mapean** y responden `404`; el esquema `auth` de proyectos ya provisionados se conserva.
- `DOMIBASE_ENABLE_STORAGE=false`: `/storage/v1` y `/api/v1/projects/{id}/buckets...`
  **no se mapean** y responden `404` sin resolver la API key. Al activarlo,
  `STORAGE_SIGNING_KEY` debe ser un secreto fuerte real (placeholder = error al arrancar).
- `DOMIBASE_ENABLE_LEGACY_MODULES=false`: las capacidades retiradas (Functions,
  Realtime, Extensiones y Auditoría global) **no se mapean**.
- Activar cualquiera de los interruptores a `true` expone solo su superficie; no se mezclan.

## 1. Superficie soportada (siempre activa)

| Capacidad | Rutas | Panel | SDK | Tests |
|---|---|---|---|---|
| Salud | `GET /health`, `GET /health/ready` | — | — | `HealthEndpointTests` |
| Login del propietario | `POST /admin/v1/login` | `LoginGate` | — | `AdminSessionServiceTests`, `ControlPlaneAuthenticationTests` (métodos no legacy) |
| Proyectos | `GET/POST /api/v1/projects`, `GET/DELETE /api/v1/projects/{id}`, `POST /provision`, `PATCH /rate-limit` | `ProjectsSection`, `ProjectOverviewSection` | — | `ControlPlaneProjectTests`, `ProjectDeletionTests`, `ProvisioningLifecycleTests`, `ProjectRateLimitTests` |
| API keys | `GET/POST /keys`, `POST /keys/{id}/rotate`, `DELETE /keys/{id}` | `ConnectionSection` (crear/listar) | — | `ApiKeyLifecycleTests` |
| Esquema: tablas y columnas | `/schema/tables`, `/schema/tables/{table}/columns` | `TableEditorSection` | — | `SchemaControlTests`, `SchemaAdminTests` |
| Esquema: políticas RLS | `/schema/tables/{table}/policies` | `TableEditorSection` | — | `SchemaControlTests`, `SchemaAdminTests` |
| Datos: vista previa | `GET /api/v1/projects/{id}/data/tables/{table}/rows` | `TableEditorSection` | — | `DataPreviewTests` |
| Datos: edición | `POST/PATCH/DELETE /api/v1/projects/{id}/data/tables/{table}/rows` | `TableEditorSection` | — | `DataPreviewTests`, `SchemaControlTests` |
| Editor SQL | `POST /api/v1/projects/{id}/sql/query` | `SqlSection` | — | `SqlQueryTests` |
| Catálogo PostgreSQL | tablas, funciones, triggers, índices y políticas | `DatabaseSection`, `PoliciesSection` | — | `SchemaAdminTests`, `SchemaControlTests` |
| Migraciones | `GET/POST /api/v1/projects/{id}/migrations` | `MigrationSection` | — | `MigrationTests` |
| Backups | `/api/v1/projects/{id}/backups...` | `BackupsSection` | — | `ProjectBackupTests`, `BackupSecurityTests` |
| Runtime REST | `GET/POST/PATCH/DELETE /rest/v1/{table}` | — | `createClient`, `from`, query builder | `RuntimeCrudTests`, `RuntimeSecurityTests` |
| Auth runtime | `POST /auth/v1/register`, `/login`, `/refresh`, `/logout` | — | — | `AuthEndpointsTests`, `RuntimeAuthTests` |
| Auth admin (Control Plane) | `/api/v1/projects/{id}/auth/users`, `/sessions`, `/roles`, `/permissions`, `/settings`, `/audit` | `AuthSection` | — | `AuthAdminEndpointsTests` |
| Diagnóstico de provisioning | `GET /api/v1/projects/{id}/provisioning-operations` | — | — | `ProvisioningLifecycleTests` |
| Storage (Control) | `GET/POST/DELETE /api/v1/projects/{id}/buckets`, objetos vía `.../buckets/{bucketId}/objects`, `.../move`, `.../signed/{*path}` | `BucketsSection` | — | `StorageTests`, `StorageModuleSurfaceTests` |
| Storage (Runtime) | `GET/POST/GET/DELETE /storage/v1/{bucket}...`, `POST .../move`, URL firmada `POST .../signed/{*path}`, lectura pública por slug `GET /{projectSlug}/storage/v1/{bucket}/{*path}` (solo buckets públicos, sin apikey) | — | `db.storage.from(bucket)` (upload/download/list/move/remove/createSignedUrl) | `StorageTests` |

Notas:

- `GET /schema/views` y `PATCH` de columnas existen en el backend y tienen tests, pero no se
  ofrecen en el panel; se consideran **API interna**, no contrato público.
- El panel muestra solo `anon` como rol visible en políticas RLS. Los roles `anon` y
  `authenticated` se crean en PostgreSQL porque son destino de políticas RLS.
- Auth es superficie soportada: crea usuarios finales por proyecto en el esquema `auth`
  (nunca accesible vía `/rest/v1`) y los administra desde el panel. Ver
  `docs/implementation/auth-06-admin.md`.
- Storage es superficie soportada tras `DOMIBASE_ENABLE_STORAGE=true`: buckets y objetos
  se administran desde el panel (Control, sesión del propietario) y vía Runtime/SDK con
  la `apikey` del proyecto. Buckets privados exigen usuario autenticado o URL firmada.
  Las URL firmadas incluyen `&project=` (integrado en el HMAC) y se abren sin `apikey`
  directamente en el navegador; con `apikey` presente, manda el proyecto de la clave.

## 2. Superficie latente (código conservado, apagada por defecto)

| Capacidad | Rutas que se apagan | SDK | Componente sin montar | Tests legacy |
|---|---|---|---|---|
| Functions | `/functions/v1/{name}`, `/api/v1/projects/{id}/functions` | `deferred/functions.ts` | `FunctionsSection` | `FunctionsTests` |
| Realtime | Hub `/realtime/v1` | `deferred/realtime.ts` | — | `RealtimeTests` |
| Extensiones | `GET/POST/DELETE /api/v1/projects/{id}/extensions` | — | `ExtensionsSection` | `ExtensionTests` |
| Auditoría global | `GET /api/v1/audit` | — | `AuditSection` | `AuditViewerTests`, `AuditSecurityTests` |

Con el flag legacy apagado:

- `RuntimeResolutionMiddleware` no resuelve API keys en `/functions/v1`
  ni `/realtime/v1`: la petición muere en 404 sin tocar la base de control.
- El provisioning de proyectos nuevos **omite** el esquema de Functions/Realtime.
  Storage no necesita esquema en la base del proyecto: los metadatos viven en
  `domibase_control` y los bytes en el filesystem (`STORAGE_ROOT/{projectId}/...`).
- Los proyectos ya provisionados no se modifican.

## 3. Código histórico (no es superficie)

| Documento | Estado |
|---|---|
| `docs/implementation/roadmap.md` | Histórico: fases P0–P2 completadas en su momento, no todas vigentes |
| `docs/implementation/phase-*.md` | Histórico: registro de cada fase |
| `docs/implementation/p1-*.md`, `p2-*.md` | Histórico: registro de las fases P1/P2; algunas capacidades (SQL, migraciones, backups) siguen vigentes |
| `docs/implementation/technical-audit.md` | Histórico: auditoría de 2026-11-17 |
| `docs/implementation/admin-panel-plan.md` | Histórico: reemplazado por `admin-minimal-scope.md` |

`docs/architecture/overview.md` y `docs/architecture/security.md` describen el diseño completo
(histórico y vigente). Auth se describe como superficie soportada tras
`DOMIBASE_ENABLE_AUTH`; el resto de capacidades retiradas se marcan como "latentes tras
`DOMIBASE_ENABLE_LEGACY_MODULES`".

## 4. Cómo se verifica

```powershell
# Superficie soportada (Auth y legacy con sus valores por defecto)
dotnet test backend/tests/DomiBase.UnitTests
dotnet test backend/tests/DomiBase.IntegrationTests --filter "Category!=Legacy"
dotnet test backend/tests/DomiBase.SecurityTests --filter "Category!=Legacy"

# Auth admin por proyecto
dotnet test backend/tests/DomiBase.IntegrationTests --filter "FullyQualifiedName~AuthAdminEndpointsTests"

# Storage (superficie soportada; el fixture activa DOMIBASE_ENABLE_STORAGE=true)
dotnet test backend/tests/DomiBase.IntegrationTests --filter "FullyQualifiedName~Storage"

# Panel: unitarios, tipos y build con cabeceras anti-framing
npm test --prefix frontend/admin
npm run check --prefix frontend/admin
npm run build --prefix frontend/admin

# Cabeceras reales servidas por el panel (requiere build)
curl.exe -sSI http://127.0.0.1:5190/ | Select-String -Pattern "Content-Security-Policy|X-Frame-Options"

# Superficie retirada (legacy true)
$env:DOMIBASE_ENABLE_LEGACY_MODULES = "true"
dotnet test backend/tests/DomiBase.IntegrationTests --filter "Category=Legacy"
dotnet test backend/tests/DomiBase.SecurityTests --filter "Category=Legacy"
```

Evidencia específica del flag:

- `LegacySurfaceTests`: las rutas retiradas devuelven 404 y las soportadas siguen respondiendo.
- `StorageModuleTests` / `StorageModuleSurfaceTests`: `DOMIBASE_ENABLE_STORAGE` decide el
  mapeo de buckets (Control) y `/storage/v1` (Runtime); apagado → 404, encendido → mapeado.
- `AuthModuleTests`: `DOMIBASE_ENABLE_AUTH` decide el mapeo de `/auth/v1` y admin auth.
- `AuthAdminEndpointsTests`: usuarios, sesiones, roles/permisos, settings y auditoría reales.
- `ProvisioningLifecycleTests`: el esquema `auth` (v2) existe y es idempotente al reprovisionar.
