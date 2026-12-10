# Runbook operativo — claves maestras y cierre de despliegue

**Vigente desde:** 2026-12-10
**Ámbito:** secretos de despliegue de DomiBase (no secretos de proyectos), rotación,
respaldo, recuperación y verificación de cabeceras del panel.
**Estado:** runbook documentado y verificado en local. El despliegue en el homelab
**no se ha ejecutado**: requiere autorización explícita del propietario.

Este documento cierra dos pendientes del informe técnico:

- decidir el gestor de secretos y la ubicación del respaldo de las claves maestras;
- dejar de delegar `frame-ancestors` a una plantilla sin evidencia: el panel ya emite
  la cabecera desde el propio repositorio y el proxy de producción tiene su bloque.

---

## 1. Inventario de secretos maestros

Todos viven en variables de entorno del host que ejecuta la API. Ninguno se guarda en
Git, en la imagen Docker, en `domibase_control` ni en los proyectos.

| Variable | Función | Rotación | Si se pierde |
|---|---|---|---|
| `DOMIBASE_ADMIN_TOKEN` | Token de servicio para automatizaciones y tests (el panel no lo usa) | Sustituir + reiniciar | Se rompen automatizaciones; el login del panel sigue funcionando |
| `DOMIBASE_ADMIN_USERNAME` / `DOMIBASE_ADMIN_PASSWORD` | Credenciales del propietario | Cambiar contraseña + reiniciar | Recuperable cambiando la contraseña en el entorno |
| `DOMIBASE_ADMIN_SESSION_SECRET` | Firma HMAC de las sesiones `dbsess_` | Sustituir + reiniciar | Se invalidan las sesiones activas; el propietario vuelve a entrar |
| `DOMIBASE_API_KEY_PEPPERS` | Keyring de pepper para el hash de API keys; el **primero** firma las nuevas | Añadir delante + reiniciar | Las claves emitidas con ese pepper dejan de verificar y hay que reemitirlas |
| `DOMIBASE_API_KEY_PEPPER` | Pepper histórico retirado (compatibilidad) | Solo se retira al final | Igual que el anterior |
| `DOMIBASE_SECRETS_KEYS` | Keyring AES-256-GCM; el **primero** cifra, el resto descifra | Añadir delante + reiniciar | Los ciphertexts que solo esa clave puede descifrar quedan ilegibles (ver §7) |
| `DOMIBASE_SECRETS_KEY` | Clave AES histórica para valores `v1` | Solo se retira al final | Los valores `v1` antiguos quedan ilegibles |
| `CONTROL_DB_CONNECTION_STRING` / `PROVISIONING_DB_CONNECTION_STRING` | Credenciales de PostgreSQL administrativo | `ALTER ROLE` + actualizar entorno + reiniciar | Sin acceso al panel ni al provisioning |
| `POSTGRES_PASSWORD` | Contraseña inicial del contenedor local | Solo desarrollo; `ALTER ROLE` en producción | Sin acceso a PostgreSQL |
| `STORAGE_SIGNING_KEY` | Firma de URLs de Storage (solo flag legacy) | Sustituir + reiniciar | URLs firmadas antiguas dejan de validar |

> Las contraseñas `_runtime` de cada proyecto y las claves privadas ES256 de Auth **no**
> son secretos del operador: se generan solas y se guardan cifradas con el keyring AES.

---

## 2. Decisión: fuente de verdad y respaldo

**Decisión (2026-12-10):** una única copia canónica en una **bóveda KeePassXC**
(`domibase-prod.kdbx`) guardada en el equipo cifrado del propietario, más una copia
**offline** en un USB cifrado. El host del homelab recibe los valores solo por su `.env`
(`chmod 600`, propietario del usuario de despliegue) o por variables del orquestador.

Motivos:

- no añade dependencia de un servicio externo y funciona sin red;
- la bóveda y el USB están cifrados y separados del host y del repositorio;
- permite restaurar el `.env` completo sin reconstruir valores a mano.

Reglas:

1. La bóveda guarda el `.env` de producción completo y una nota por rotación con
   **IDs de clave y fecha**, nunca valores en el repositorio, issues, chat o logs.
2. El `.env` del homelab no se versiona ni se copia a imágenes Docker.
3. Cada rotación se ensaya primero en local y se valida con §4 antes de tocar producción.
4. El respaldo se verifica abriendo la bóveda y comparando un checksum del `.env`
   restaurado; un respaldo que no se ha restaurado nunca no es un respaldo.

---

## 3. Generar valores

En PowerShell (Windows) o `pwsh` (Ubuntu):

```powershell
# Token de servicio, secreto de sesión y peppers: 32 bytes aleatorios en base64
[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))

# Clave AES-256 exacta (32 bytes en base64)
[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))

# ID de clave AES: 1-32 caracteres, letras/dígitos/-/_
"rot-" + (Get-Date -Format "yyyyMMdd")
```

En Linux, equivalente: `openssl rand -base64 32`.

Restricciones que valida el arranque:

- `DOMIBASE_ADMIN_TOKEN` y cada pepper: mínimo 16 caracteres; `DOMIBASE_ADMIN_PASSWORD`:
  mínimo 12; `DOMIBASE_ADMIN_SESSION_SECRET`: mínimo 32.
- Cada clave de `DOMIBASE_SECRETS_KEYS`: base64 que decodifica **exactamente 32 bytes**.
- IDs AES únicos; no se admiten duplicados ni IDs desconocidos al descifrar.

---

## 4. Verificación del estado actual

Antes y después de cualquier rotación:

```powershell
# 1) Liveness y readiness
Invoke-RestMethod http://127.0.0.1:5080/health
Invoke-RestMethod http://127.0.0.1:5080/health/ready

# 2) Login del propietario (no imprime el token)
$body = @{
  username = $env:DOMIBASE_ADMIN_USERNAME
  password = $env:DOMIBASE_ADMIN_PASSWORD
} | ConvertTo-Json
$login = Invoke-RestMethod -Method Post -Uri http://127.0.0.1:5080/admin/v1/login `
  -ContentType "application/json" -Body $body
if (-not $login.token) { throw "Login sin token" }

# 3) Un proyecto real sigue sirviendo datos con una clave pública existente.
#    Un 200 demuestra que el pepper verifica y que la contraseña Runtime descifra;
#    RLS puede devolver [] y sigue siendo un 200 válido. No imprimir la clave.
$publicKey = "db_public_..."
Invoke-RestMethod -Headers @{ apikey = $publicKey } `
  "http://127.0.0.1:5080/rest/v1/contactos?select=id&limit=1"
```

La tabla del ejemplo (`contactos`) debe existir en el proyecto con `SELECT` concedido y
RLS aplicable. Un `401/404` de Runtime indica resolución fallida; un `503` suele ser
credenciales Runtime no descifrables.

Cobertura de claves AES en uso (solo IDs, nunca texto plano). Ejecutar contra
`domibase_control`:

```sql
SELECT 'projects' AS source,
       split_part(runtime_password_ciphertext, '.', 2) AS key_id,
       count(*) AS rows
FROM projects
WHERE runtime_password_ciphertext LIKE 'v2.%'
GROUP BY 2
UNION ALL
SELECT 'project_auth_keys',
       split_part(private_key_ciphertext, '.', 2),
       count(*)
FROM project_auth_keys
WHERE private_key_ciphertext LIKE 'v2.%'
GROUP BY 2
ORDER BY 1, 2;

-- Valores heredados que aún dependen de DOMIBASE_SECRETS_KEY (legacy v1)
SELECT count(*) FROM projects WHERE runtime_password_ciphertext LIKE 'v1.%';
SELECT count(*) FROM project_auth_keys WHERE private_key_ciphertext LIKE 'v1.%';
```

Mientras el resultado incluya un `key_id`, **ese keyring debe permanecer configurado**.

---

## 5. Rotación del pepper de API keys

El pepper no deja marca en el hash: no se puede saber qué pepper verificó cada clave.
Por eso la retirada es posicional y conservadora.

1. Generar `PEPPER_NUEVO`.
2. Editar el entorno dejando el nuevo primero y todos los anteriores detrás:

   ```dotenv
   DOMIBASE_API_KEY_PEPPERS=<PEPPER_NUEVO>,<PEPPER_ACTUAL>,...
   # DOMIBASE_API_KEY_PEPPER se conserva con el valor histórico mientras exista cualquier
   # clave emitida antes de la rotación.
   ```

3. Reiniciar la API (en local: `docker compose up -d api`; en producción, reinicio del
   servicio aprobado) y ejecutar §4 completo, incluida una clave pública existente.
4. Crear una clave nueva y comprobar que resuelve; comprobar también que una clave
   antigua sigue resolviendo:

   ```powershell
   $headers = @{ "X-DomiBase-Admin-Token" = $login.token }
   $created = Invoke-RestMethod -Method Post -Headers $headers `
     "http://127.0.0.1:5080/api/v1/projects/<projectId>/keys" `
     -ContentType "application/json" `
     -Body (@{ kind = "public"; label = "post-rotation" } | ConvertTo-Json)

   Invoke-RestMethod -Headers @{ apikey = $created.key } `
     "http://127.0.0.1:5080/rest/v1/contactos?select=id&limit=1"
   ```

   `$login` viene de §4. El valor completo de la clave solo aparece en la respuesta de
   creación; no se imprime ni se persiste.
5. Retirar el pepper viejo **solo** después de revocar o rotar todas las claves emitidas
   antes de la rotación. Reiniciar y repetir §4.

Rotación de una API key concreta (sin tocar el keyring):

```powershell
$headers = @{ "X-DomiBase-Admin-Token" = $login.token }
Invoke-RestMethod -Method Post -Headers $headers `
  "http://127.0.0.1:5080/api/v1/projects/<projectId>/keys/<keyId>/rotate" `
  -ContentType "application/json" -Body (@{ overlapMinutes = 60 } | ConvertTo-Json)
```

La clave anterior queda revocada y solo resuelve durante la ventana de solapamiento.

---

## 6. Rotación del keyring AES

1. Generar `CLAVE_NUEVA` y un `ID_NUEVO` (`rot-YYYYMMDD`).
2. Editar el entorno dejando la nueva primera y las anteriores detrás:

   ```dotenv
   DOMIBASE_SECRETS_KEYS=<ID_NUEVO>:<CLAVE_NUEVA>,<ID_ACTUAL>:<CLAVE_ACTUAL>,...
   # DOMIBASE_SECRETS_KEY se conserva mientras queden valores v1.
   ```

3. Reiniciar y ejecutar §4. La lectura de un proyecto antiguo demuestra que los
   ciphertexts `v2.<id-anterior>` siguen descifrándose.
4. Crear un proyecto nuevo y comprobar su Runtime: el ciphertext nuevo debe llevar
   `v2.<ID_NUEVO>` (ver consulta de §4).
5. Retirar una entrada antigua solo cuando la consulta de §4 ya no la devuelva. Repetir
   el reinicio y §4.

La rotación AES es **diferida**: no hay re-cifrado masivo. Mantener las claves retiradas
hasta que el último valor migre por sí solo (proyecto reprovisionado o nueva clave).

---

## 7. Recuperación si se pierde una clave maestra

Restaurar primero desde la bóveda (§2) y reiniciar. Si la copia es irrecuperable:

| Pérdida | Consecuencia | Remediación |
|---|---|---|
| Pepper | Las claves emitidas con él no verifican | Revocar las claves afectadas y emitir nuevas; actualizar las aplicaciones |
| Clave AES | No se pueden descifrar contraseñas Runtime ni claves privadas Auth afectadas | Reprovisionar cada proyecto (regenera la contraseña Runtime y la cifra con la clave activa) y, para Auth, retirar la clave de firma ilegible antes de reprovisionar |
| Secreto de sesión | Sesiones del panel invalidadas | El propietario vuelve a iniciar sesión |
| Contraseña PostgreSQL | Sin acceso administrativo | `ALTER ROLE` desde una sesión privilegiada local del servidor |

Para Auth, la retirada de una clave ilegible es una operación manual sobre
`domibase_control` que requiere aprobación del propietario:

```sql
UPDATE project_auth_keys
SET retired_at = now()
WHERE project_id = '<projectId>' AND retired_at IS NULL;
```

Después, `POST /api/v1/projects/<projectId>/provision` crea una clave ES256 nueva. Los
tokens de usuario emitidos con la clave anterior dejan de validar (comportamiento
esperado). **Los datos de los proyectos no se cifran con este keyring**: no se pierden.

---

## 8. Rotación de credenciales administrativas

- **Token de servicio:** sustituir `DOMIBASE_ADMIN_TOKEN`, reiniciar y actualizar las
  automatizaciones. El panel no se ve afectado.
- **Contraseña del propietario:** cambiar `DOMIBASE_ADMIN_PASSWORD` (mínimo 12
  caracteres), reiniciar y comprobar el login. No invalida sesiones ya emitidas salvo que
  también se rote el secreto de sesión.
- **Secreto de sesión:** sustituir `DOMIBASE_ADMIN_SESSION_SECRET`, reiniciar; todas las
  sesiones `dbsess_` dejan de validar.
- **PostgreSQL administrativo:** en el servidor,

  ```sql
  ALTER ROLE domibase_admin WITH PASSWORD '<nueva>';
  ```

  actualizar `CONTROL_DB_CONNECTION_STRING`, `PROVISIONING_DB_CONNECTION_STRING` y el
  `.env` del compose, y reiniciar la API. En local, el `POSTGRES_PASSWORD` del compose
  solo aplica al crear el volumen; un cambio exige `ALTER ROLE`.

---

## 9. Cabeceras anti-framing del panel

`frame-ancestors` **se ignora dentro de `<meta>`**: debe viajar como cabecera HTTP.

- **Repositorio:** `frontend/admin/vite.config.ts` aplica a `server` y `preview`:

  ```text
  Content-Security-Policy: frame-ancestors 'none'
  X-Frame-Options: DENY
  X-Content-Type-Options: nosniff
  Referrer-Policy: no-referrer
  ```

  El contenedor del panel ejecuta `vite preview`, así que la cabecera viaja con la
  imagen. La CSP del `<meta>` sigue cubriendo `default-src`, `script-src`, etc., y
  **no** incluye `frame-ancestors` a propósito.
- **Proxy de producción (Nginx Proxy Manager → Advanced):**

  ```nginx
  add_header Content-Security-Policy "frame-ancestors 'none';" always;
  add_header X-Frame-Options "DENY" always;
  add_header X-Content-Type-Options "nosniff" always;
  add_header Referrer-Policy "no-referrer" always;
  ```

  Si el proxy sirve el panel como estático en lugar de reenviar al contenedor, este
  bloque es obligatorio: el servidor estático no hereda la configuración de Vite.

Verificación:

```powershell
curl.exe -sSI http://127.0.0.1:5190/ | Select-String -Pattern "Content-Security-Policy|X-Frame-Options"
# Esperado:
# Content-Security-Policy: frame-ancestors 'none'
# X-Frame-Options: DENY
```

En producción, repetir contra `https://<panel>/` y comprobar además que
`<meta http-equiv="Content-Security-Policy">` no contiene `frame-ancestors`.

---

## 10. Cierre de despliegue en el homelab (pendiente de autorización)

Checklist previo:

- [ ] Inventario de contenedores, redes, puertos y volúmenes del homelab.
- [ ] Credencial de provisioning reducida a `CREATEDB`/`CREATEROLE` + acceso a
      `domibase_control`.
- [ ] `.env` de producción creado desde la bóveda, con permisos `600`.
- [ ] `RUNTIME_DB_SSL_MODE` endurecido y TLS terminado en el proxy externo.
- [ ] Bloque de cabeceras del panel añadido al proxy (§9).
- [ ] Backups del volumen PostgreSQL y de la bóveda verificados.
- [ ] Puerto de PostgreSQL **no** publicado en interfaces públicas.

Pasos (solo con aprobación explícita; **no ejecutados**):

```powershell
docker compose build
docker compose up -d
curl.exe -sS http://127.0.0.1:5080/health/ready
curl.exe -sSI http://127.0.0.1:5190/ | Select-String -Pattern "frame-ancestors"
```

La publicación de `bladdy34/domibase-api` sigue sin autorizarse.

---

## 11. Registro de rotaciones

Añadir una fila por rotación en la nota de la bóveda (no en Git):

| Fecha | Secreto | ID/versión nueva | Entradas retiradas | Verificación §4 | Responsable |
|---|---|---|---|---|---|
| `<fecha>` | `<pepper o keyring AES>` | `<id>` | `<entradas>` | pendiente | propietario |

---

## 12. Qué no hacer

- No versionar `.env`, la bóveda, el USB ni valores de claves.
- No reordenar `DOMIBASE_API_KEY_PEPPERS`: el primero es el activo.
- No retirar un pepper mientras existan claves emitidas antes de la rotación.
- No retirar una clave AES mientras la consulta de §4 la muestre en uso.
- No tocar `domibase_control` para cambiar contraseñas Runtime: se regeneran
  reprovisionando.
- No reiniciar sin haber respaldado y validado antes el keyring completo.
- No publicar la API, el panel ni PostgreSQL fuera del proxy/loopback sin TLS.
