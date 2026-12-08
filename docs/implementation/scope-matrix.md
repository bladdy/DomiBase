# Matriz de superficie: soportado, latente e histórico

**Vigente desde:** 2026-12-07
**Fuente de las decisiones:** `PRODUCT.md` y `docs/implementation/admin-minimal-scope.md`.

El producto soportado es el flujo mínimo:

`Login → Proyectos → PostgreSQL → Tablas/campos/registros → Conexión → SDK`

Todo lo demás sigue en el repositorio, pero **deja de estar expuesto por defecto**. El host
lo controla con una sola variable:

```dotenv
DOMIBASE_ENABLE_LEGACY_MODULES=false   # valor por defecto
```

- `false`: las rutas retiradas **no se mapean** y responden `404`.
- `true`: se reactiva el código histórico, solo para tests legacy o verificación puntual.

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
| Runtime REST | `GET/POST/PATCH/DELETE /rest/v1/{table}` | — | `createClient`, `from`, query builder | `RuntimeCrudTests`, `RuntimeSecurityTests` |
| Diagnóstico de provisioning | `GET /api/v1/projects/{id}/provisioning-operations` | — | — | `ProvisioningLifecycleTests` |

Notas:

- `GET /schema/views`, `GET /schema/functions`, los índices y `PATCH` de columnas existen en el
  backend y tienen tests, pero no están en la UI mínima. Se consideran **API interna**, no
  contrato público: no se documentan como soportados ni se prometen en el panel.
- El panel muestra solo `anon` como rol visible. Los roles `anon` y `authenticated` se siguen
  creando en PostgreSQL porque son destino de políticas RLS, no porque exista Auth de usuarios
  finales.

## 2. Superficie latente (código conservado, apagado por defecto)

| Capacidad | Rutas que se apagan | SDK | Componente sin montar | Tests legacy |
|---|---|---|---|---|
| Auth de usuarios finales | `/auth/v1/register`, `/login`, `/refresh`, `/logout` | `deferred/auth.ts` | — | `AuthEndpointsTests`, `AuthServiceDirectTests`, `AuthUserRepositoryTests`, `RuntimeAuthTests` |
| Storage | `/storage/v1/{bucket}...`, `/api/v1/projects/{id}/buckets` | `deferred/storage.ts` | `BucketsSection` | `StorageTests` |
| Functions | `/functions/v1/{name}`, `/api/v1/projects/{id}/functions` | `deferred/functions.ts` | `FunctionsSection` | `FunctionsTests` |
| Realtime | Hub `/realtime/v1` | `deferred/realtime.ts` | — | `RealtimeTests` |
| SQL Editor | `POST /api/v1/projects/{id}/sql/query` | — | `SqlSection` | `SqlQueryTests` |
| Migraciones | `GET/POST /api/v1/projects/{id}/migrations` | — | `MigrationSection` | `MigrationTests` |
| Extensiones | `GET/POST/DELETE /api/v1/projects/{id}/extensions` | — | `ExtensionsSection` | `ExtensionTests` |
| Backups | `/api/v1/projects/{id}/backups...` | — | `BackupsSection` | `ProjectBackupTests`, `BackupSecurityTests` |
| Auditoría | `GET /api/v1/audit` | — | `AuditSection` | `AuditViewerTests`, `AuditSecurityTests` |

Con el flag apagado:

- `RuntimeResolutionMiddleware` no resuelve API keys en `/auth/v1`, `/storage/v1`,
  `/functions/v1` ni `/realtime/v1`: la petición muere en 404 sin tocar la base de control.
- El provisioning de proyectos nuevos **omite el esquema `auth`** (`auth.users`,
  `auth.refresh_tokens`). Los roles `anon`/`authenticated` se crean igual.
- Los proyectos ya provisionados no se modifican: conservan su esquema `auth` si lo tenían.

## 3. Código histórico (no es superficie)

| Documento | Estado |
|---|---|
| `docs/implementation/roadmap.md` | Histórico: fases P0–P2 completadas en su momento, no todas vigentes |
| `docs/implementation/phase-*.md` | Histórico: registro de cada fase |
| `docs/implementation/p1-*.md`, `p2-*.md` | Histórico: extensiones retiradas |
| `docs/implementation/technical-audit.md` | Histórico: auditoría de 2026-11-17 |
| `docs/implementation/admin-panel-plan.md` | Histórico: reemplazado por `admin-minimal-scope.md` |

`docs/architecture/overview.md` y `docs/architecture/security.md` describen el diseño completo
(histórico y vigente). Cuando una capacidad está retirada, se marca explícitamente como
"latente tras `DOMIBASE_ENABLE_LEGACY_MODULES`".

## 4. Cómo se verifica

```powershell
# Superficie soportada (flag false / ausente)
dotnet test backend/tests/DomiBase.UnitTests
dotnet test backend/tests/DomiBase.IntegrationTests --filter "Category!=Legacy"
dotnet test backend/tests/DomiBase.SecurityTests --filter "Category!=Legacy"

# Superficie retirada (flag true)
$env:DOMIBASE_ENABLE_LEGACY_MODULES = "true"
dotnet test backend/tests/DomiBase.IntegrationTests --filter "Category=Legacy"
dotnet test backend/tests/DomiBase.SecurityTests --filter "Category=Legacy"
```

Evidencia específica del flag:

- `LegacySurfaceTests`: las rutas retiradas devuelven 404 y las soportadas siguen respondiendo.
- `ProvisioningLifecycleTests`: el esquema `auth` existe solo cuando el flag está activo.
