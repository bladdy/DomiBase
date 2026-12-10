# DomiBase Auth — estado de superficie (post-reactivación)

*Última actualización: 2026-12-09*

## Estado actual

DomiBase separa dos interruptores independientes:

```dotenv
DOMIBASE_ENABLE_AUTH=true               # Auth por proyecto (por defecto)
DOMIBASE_ENABLE_LEGACY_MODULES=false    # Storage/Functions/Realtime/Extensions/Audit global
```

### 1. Superficie soportada

**Base (siempre activa):**

- Health: `GET /health`, `GET /health/ready`
- Admin login del propietario: `POST /admin/v1/login`
- Proyectos: `GET/POST /api/v1/projects`, `GET/DELETE /api/v1/projects/{id}`
- API keys: `GET/POST /keys`, `POST /keys/{id}/rotate`, `DELETE /keys/{id}`
- REST data: `GET/POST/PATCH/DELETE /rest/v1/{table}` (solo tablas de `public`)
- Esquema/tablas/políticas: `/schema/tables`, `/schema/tables/{table}/columns`,
  `/schema/tables/{table}/policies`
- Datos: vista previa y edición
- Editor SQL: `POST /api/v1/projects/{id}/sql/query`
- Catálogo PostgreSQL: funciones, triggers, índices y políticas (`DatabaseSection`)
- Migraciones: `GET/POST /api/v1/projects/{id}/migrations`
- Backups: `/api/v1/projects/{id}/backups...`
- Rate limits

**Auth por proyecto (tras `DOMIBASE_ENABLE_AUTH`, por defecto `true`):**

- Runtime: `POST /auth/v1/register`, `/login`, `/refresh`, `/logout`
- Admin: `/api/v1/projects/{id}/auth/users`, `/sessions`, `/roles`, `/permissions`,
  `/settings`, `/audit`
- Panel: pestaña **Autenticación** (`AuthSection`) con Usuarios, Sesiones, Roles,
  Permisos, Configuración y Auditoría.
- Esquema `auth` en cada base de proyecto (`domibase_<slug>`), provisionado siempre y
  actualizado de forma idempotente al reprovisionar (v2: `settings`, `email_templates`,
  columnas nuevas en `users`/`refresh_tokens`, PKs en `user_roles`/`role_permissions`).

Con `DOMIBASE_ENABLE_AUTH=false` las rutas `/auth/v1` y las rutas admin de auth **no se
mapean** (404); el esquema `auth` ya existente se conserva. Detalle en
`docs/implementation/auth-06-admin.md` y `docs/implementation/scope-matrix.md`.

### 2. Superficie latente (`DOMIBASE_ENABLE_LEGACY_MODULES=false`)

| Capacidad | Rutas que no se mapean |
|---|---|
| Storage | `/storage/v1/{bucket}...` |
| Functions | `/functions/v1/{name}` |
| Realtime | Hub `/realtime/v1` |
| Extensiones | `GET/POST/DELETE /api/v1/projects/{id}/extensions` |
| Auditoría global | `GET /api/v1/audit` |

### 3. Código histórico conservado (en el repositorio, sin mapeo)

- `StorageService`, `FunctionsService`, `RealtimeHub`, endpoints de extensiones y
  auditoría global.
- SDK TypeScript `deferred/storage.ts`, `deferred/functions.ts`, `deferred/realtime.ts`,
  `deferred/auth.ts` (el módulo Auth real vive en la superficie soportada del backend;
  el SDK público de datos sigue siendo mínimo y no expone `auth.*`).
- Componentes sin montar: `BucketsSection`, `FunctionsSection`, `ExtensionsSection`,
  `AuditSection`.
- Tests legacy: `StorageTests`, `FunctionsTests`, `RealtimeTests`, `ExtensionTests`,
  `AuditViewerTests`, `AuditSecurityTests`.
- SQL, migraciones, backups, `SqlSection`, `MigrationSection`, `BackupsSection` y sus tests
  (`SqlQueryTests`, `MigrationTests`, `ProjectBackupTests`, `BackupSecurityTests`) forman
  parte de la superficie soportada.

### 4. Esquema y limpieza

- 4 migraciones vacías eliminadas y paneles huérfanos retirados.
- Archivos temporales del SDK (`client.original.ts`, `client.ts.backup`, `client.ts.fixed`,
  `client.ts.orig`, `client.ts.original`, `tsconfig.json.bak`) eliminados; solo quedan los
  seis módulos fuente reales.
- El esquema `auth` se aplica desde `ProjectProvisioner.ApplyAuthSchemaAsync`.

## Verificación

```powershell
cd backend
dotnet build DomiBase.sln
dotnet test tests/DomiBase.UnitTests
dotnet test tests/DomiBase.IntegrationTests --filter "FullyQualifiedName~AuthAdminEndpointsTests"

cd ..\frontend\admin
npm run check
npx vitest run src
npm run build

cd ..\..\packages\client
npm test
```
