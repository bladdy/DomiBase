# Auth — subfase 2.6: administración y panel por proyecto

*Última actualización: 2026-12-09*

Documenta la superficie de administración de Auth por proyecto: endpoints del Control
Plane y la sección **Autenticación** del panel privado. Complementa
`auth-01-foundations.md` … `auth-05-sdk.md` (runtime, esquema y SDK).

## 1. Alcance de esta subfase

Implementado y verificado:

- **Usuarios finales** del proyecto: listar, crear, consultar, editar, eliminar,
  cambiar contraseña y asignar roles.
- **Sesiones** (`auth.refresh_tokens`): listar, filtrar por usuario, revocar una y
  revocar todas las de un usuario.
- **Roles** y **permisos**: CRUD de ambos y asignación de permisos a roles / roles a
  usuarios.
- **Configuración** (`auth.settings`): registro, confirmación de email, vidas de tokens,
  `site_url` y `redirect_urls`.
- **Auditoría** (`auth.audit_events`): listado con filtros por acción y usuario.
- **Panel**: pestaña **Autenticación** dentro de un proyecto, con sub-pestañas
  Usuarios / Sesiones / Roles / Permisos / Configuración / Auditoría.

Fuera de alcance (no simulado):

- SMTP y entrega real de emails.
- Verificación de email, recuperación de contraseña, invitaciones y magic links (las
  plantillas `auth.email_templates` existen como semilla, pero no hay envío).
- MFA, Passkeys y OAuth.

## 2. Flag y separación de superficies

Auth tiene su **propio** interruptor; no depende de `DOMIBASE_ENABLE_LEGACY_MODULES`.

```dotenv
DOMIBASE_ENABLE_AUTH=true   # valor por defecto (ausente o vacío => true)
```

- `true`: se mapean `/auth/v1` (runtime) **y** `/api/v1/projects/{id}/auth/...`
  (Control Plane) y el provisioning crea/actualiza el esquema `auth`.
- `false`: ninguna de esas rutas se mapea; responden **404**. El esquema `auth` de
  proyectos ya provisionados se conserva.
- `DOMIBASE_ENABLE_LEGACY_MODULES` sigue gobernando solo Storage, Functions, Realtime,
  Extensiones y Auditoría global. SQL, migraciones, backups y catálogo PostgreSQL son
  superficie soportada y se mapean siempre.

Ver `docs/implementation/scope-matrix.md`.

## 3. Superficie HTTP (Control Plane)

Todas las rutas viven bajo `/api/v1/projects/{projectId}/auth` y quedan protegidas por
`AdminAuthenticationMiddleware`. **Nunca** son alcanzables desde el Runtime ni con una
API key pública. La autenticación es el token administrativo del propietario
(`X-DomiBase-Admin-Token`).

| Método | Ruta | Descripción |
|---|---|---|
| `GET` | `/users` | Lista paginada. Query: `search`, `status` (`active`/`disabled`/`banned`), `page`, `pageSize` (máx. 100). |
| `GET` | `/users/{userId}` | Detalle de un usuario. |
| `POST` | `/users` | Crea usuario (`email`, `password`, `displayName?`, `phone?`, `emailConfirmed`, `roleIds?`). |
| `PATCH` | `/users/{userId}` | Actualiza `displayName`, `phone`, `emailConfirmed`, `disabled`. |
| `DELETE` | `/users/{userId}` | Elimina usuario; desvincula auditoría e invitaciones en la misma transacción. |
| `PUT` | `/users/{userId}/password` | Reemplaza la contraseña (hash Argon2id). |
| `PUT` | `/users/{userId}/roles` | Reemplaza el conjunto de roles (`roleIds`). |
| `DELETE` | `/users/{userId}/sessions` | Revoca todas las sesiones del usuario; devuelve `{ revoked }`. |
| `GET` | `/sessions` | Lista paginada; filtro opcional `userId`. |
| `DELETE` | `/sessions/{sessionId}` | Revoca una sesión concreta. |
| `GET` | `/roles` | Lista roles con contadores de usuarios y permisos. |
| `POST` | `/roles` | Crea rol (`name`, `description?`). |
| `PATCH` | `/roles/{roleId}` | Actualiza nombre/descripción. |
| `DELETE` | `/roles/{roleId}` | Elimina rol y sus asignaciones. |
| `GET` | `/roles/{roleId}/permissions` | Devuelve `{ permissionIds }`. |
| `PUT` | `/roles/{roleId}/permissions` | Reemplaza permisos del rol (`permissionIds`). |
| `GET` | `/permissions` | Lista permisos (`name`, `resource`, `action`). |
| `POST` | `/permissions` | Crea permiso. |
| `DELETE` | `/permissions/{permissionId}` | Elimina permiso. |
| `GET` | `/settings` | Lee la fila única de `auth.settings`. |
| `PATCH` | `/settings` | Actualiza parcialmente la configuración. |
| `GET` | `/audit` | Lista eventos; filtros `action`, `userId`, `page`, `pageSize`. |

Los errores reutilizan el sobre canónico del Control Plane
(`{ error: { code, message, hint? } }`): `VALIDATION_ERROR` (400), `NOT_FOUND` (404),
`CONFLICT` (409), `FORBIDDEN` (403), etc.

## 4. Semántica de escritura

### Usuarios

- `POST /users`: email válido (≤254), contraseña 8–1024, `displayName` ≤100,
  `phone` ≤40. Email normalizado a minúsculas. Email duplicado ⇒ `CONFLICT`.
- `PATCH /users/{id}`:
  - `displayName` y `phone` usan `COALESCE`: omitirlos o enviarlos `null` **no** borra
    el valor existente; un string vacío se normaliza a `null` y tampoco borra.
  - `emailConfirmed` fija/limpia `email_verified_at`.
  - `disabled` fija/limpia `disabled_at`.
- `DELETE /users/{id}`: en una transacción, `auth.audit_events.user_id` y
  `auth.invitations.invited_by` pasan a `NULL` antes de borrar el usuario, para
  conservar el historial.
- Un **login o registro correcto** en `/auth/v1` actualiza `last_sign_in_at` (y
  `updated_at`) del usuario; la tabla del panel lo muestra en **Último acceso**.

### Contraseñas

- Hashing con **Argon2id** (`IPasswordHasher`), formato PHC.
- Longitud mínima de administración: 8 caracteres (independiente del valor
  `passwordMinLength` de settings, que gobierna el registro público).

### Roles y permisos

- `name`/`resource`/`action` son obligatorios y ≤64 caracteres.
- Nombres de rol y de permiso son únicos por proyecto; duplicado ⇒ `CONFLICT`.
- Las asignaciones se reemplazan completas (`PUT`), ignorando GUID vacíos y duplicados.

### Configuración (`auth.settings`)

- `passwordMinLength` ∈ [6, 128].
- `accessTokenLifetimeMinutes` ∈ [5, 1440].
- `refreshTokenLifetimeDays` ∈ [1, 365].
- `redirectUrls` ≤ 20 entradas; cada una debe ser URL absoluta `http(s)` o una ruta
  que empiece por `/`.
- `site_url` usa `COALESCE`: omitirlo conserva el valor; cadena vacía lo borra.
- `redirect_urls` solo se actualiza cuando el campo se envía.

## 5. Auditoría

Cada cambio administrativo escribe un evento best-effort en `auth.audit_events`
(un fallo de auditoría se registra en el log del host y **no** revierte el cambio):

`admin.user_created`, `admin.user_updated`, `admin.user_disabled`,
`admin.user_deleted`, `admin.password_changed`, `admin.user_roles_updated`,
`admin.user_sessions_revoked`, `admin.session_revoked`, `admin.role_created`,
`admin.role_updated`, `admin.role_deleted`, `admin.role_permissions_updated`,
`admin.permission_created`, `admin.permission_deleted`, `admin.settings_updated`.

Los inicios de sesión del runtime agregan sus propios eventos desde `AuthService`.

## 6. Implementación

- `DomiBase.Application/Auth/Admin/AuthAdminService.cs` — validación, hashing y
  auditoría; no contiene SQL.
- `DomiBase.Application/Auth/Admin/IProjectAuthAdmin.cs` — contrato SQL y DTOs
  (`AuthAdminModels.cs`).
- `DomiBase.Provisioning/NpgsqlProjectAuthAdmin.cs` — implementación privilegiada:
  SQL parametrizado, identificadores entre comillas, `SET ROLE` al owner del proyecto.
- `DomiBase.Api/Endpoints/AuthAdminEndpoints.cs` — contrato HTTP, gateado por
  `authEnabled`.

## 7. Panel (`frontend/admin`)

- `lib/control-client.ts`: tipos y métodos `listAuthUsers`, `getAuthUser`,
  `createAuthUser`, `updateAuthUser`, `deleteAuthUser`, `setAuthUserPassword`,
  `setAuthUserRoles`, `listAuthSessions`, `revokeAuthSession`,
  `revokeAuthUserSessions`, `listAuthRoles`, `createAuthRole`, `updateAuthRole`,
  `deleteAuthRole`, `listAuthRolePermissions`, `setAuthRolePermissions`,
  `listAuthPermissions`, `createAuthPermission`, `deleteAuthPermission`,
  `getAuthSettings`, `updateAuthSettings`, `listAuthAudit`.
- `components/AuthSection.tsx`: sub-pestañas Usuarios / Sesiones / Roles / Permisos /
  Configuración / Auditoría con estados de carga, vacío y error, y confirmaciones de
  borrado.
- Integrada en `components/TabRail.tsx` (`SectionId`) y `App.tsx` (`sectionTitles`,
  `tabsWithCount`, `panel-auth`).

La tabla de usuarios sigue la referencia de Supabase (UID, Nombre visible, Email,
Teléfono, Proveedores, Roles, Último acceso, Creado, Estado, Acciones) y muestra el
vacío **"No hay usuarios en este proyecto"** cuando no hay cuentas.

## 8. Verificación

```powershell
# Backend
cd backend
dotnet build DomiBase.sln
dotnet test tests/DomiBase.UnitTests
dotnet test tests/DomiBase.IntegrationTests --filter "FullyQualifiedName~AuthAdminEndpointsTests"

# Panel
cd ..\frontend\admin
npm run check
npx vitest run src
npm run build
```

`AuthAdminEndpointsTests` cubre: ciclo de vida de usuario, roles/permisos, listar y
revocar sesiones, settings + auditoría, que `last_sign_in_at` se actualiza tras un login
runtime, y que las rutas exigen autenticación (401).

### Verificación E2E en vivo (2026-12-09)

Con `domibase-api` y `domibase-admin` reconstruidos localmente (sin publicar imágenes) y
PostgreSQL sin tocar:

1. Panel (`http://127.0.0.1:5190`): pestaña **Autenticación** con las seis sub-pestañas.
2. Usuarios vacío → **Añadir usuario** → el usuario aparece con UID, nombre, email,
   teléfono, proveedor `email`, fecha y estado.
3. **Editar** muestra contraseña, email confirmado, deshabilitado, roles, revocar sesiones
   y eliminar usuario.
4. **Auditoría** lista `admin.user_created` / `admin.user_deleted` reales.
5. **Configuración** guarda y revierte `site_url` (validado y restaurado).
6. Eliminar usuario con confirmación deja el vacío **"No hay usuarios en este proyecto"**.
7. Runtime: `POST /auth/v1/register` y `/login` con una clave pública temporal; el panel
   muestra `last_sign_in_at` y las sesiones, y se revocaron correctamente.
8. Limpieza: usuario, clave y `site_url` restaurados; auditoría conservada.

## 9. Provisioning del esquema `auth` (v2)

`ProjectProvisioner.ApplyAuthSchemaAsync` crea/actualiza de forma idempotente:

- `auth.users` con `email_verified_at`, `disabled_at`, `banned_until`, `phone`,
  `display_name`, etc.
- `auth.refresh_tokens` con `family_id`, `consumed_at`, `revoked_at`, `user_agent`, `ip`.
- `auth.roles`, `auth.permissions`, `auth.user_roles`, `auth.role_permissions`
  (con PKs para `ON CONFLICT` idempotente).
- `auth.settings` (fila única).
- `auth.email_templates` con semillas `confirmation`, `recovery`, `invitation`,
  `magic_link`.

Reprovisionar un proyecto existente con `POST /api/v1/projects/{id}/provision` aplica
estas actualizaciones sin borrar datos.
