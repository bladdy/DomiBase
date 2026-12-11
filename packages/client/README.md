# @domibase/client

SDK TypeScript propio de DomiBase para la API pública de datos (`/rest/v1`) y para Storage (`/storage/v1`). Permite consultar y escribir filas, y subir/descargar/listar/mover/borrar archivos usando la API key pública de un proyecto.

> - **Versión actual:** `0.3.1` (tag `latest`).
> - **API incluida:** CRUD de datos (`/rest/v1`) y Storage (`/storage/v1`, requiere `DOMIBASE_ENABLE_STORAGE=true` en el servidor).
> - **Superficie latente (opcional):** `auth`, `realtime`, `functions`, conservados como código diferido en `deferred/` y **fuera de los exports públicos**.
> - Los módulos diferidos solo se activan en el servidor con su flag; no forman parte del contrato del paquete npm.

El SDK es solo un cliente HTTP: **no incluye servidor, PostgreSQL ni panel de administración**. Necesitas un backend DomiBase accesible y un proyecto provisionado.

## Requisitos

- Node.js `>= 20`, o navegador/bundler con `fetch` disponible.
- ESM: usa `import`. `require("@domibase/client")` no está soportado.
- Backend DomiBase en ejecución y proyecto en estado `Ready`.
- Clave pública con formato `db_public_...`.
- Tabla expuesta y permisos/RLS configurados en el servidor.
- Para Storage: `DOMIBASE_ENABLE_STORAGE=true` en el servidor y los buckets ya creados (panel o Control API; el SDK no crea buckets).

## Instalación

```bash
npm i @domibase/client
```

Versión publicada: `0.3.1` (tag `latest`). Para fijar la versión exacta:

```bash
npm i @domibase/client@0.3.1
```

Esta versión incluye la API de datos (`createClient`, `from` y query builder) y Storage (`db.storage.from(bucket)`). No expone métodos de auth, realtime ni functions.

## Inicio rápido

```ts
import { createClient } from "@domibase/client";

const db = createClient({
  url: "https://api.tudominio.com",
  projectKey: "db_public_xxx"
});

const { data, error, count } = await db
  .from("contactos")
  .select("id,nombre,email")
  .eq("estado", "nuevo")
  .order("created_at", { ascending: false })
  .limit(20);

if (error) {
  console.error(error.code, error.message, error.status);
} else {
  console.log(data, count);
}
```

`url` debe ser absoluta `http(s)`, sin credenciales, query ni hash; se normaliza sin barra final. `projectKey` debe empezar por `db_public_`. Una configuración inválida lanza `DomiBaseError` con `code: "INVALID_CONFIG"`.

> `http://localhost:5080` solo funciona si el backend corre en la **misma máquina** que ejecuta este código. En producción usa la URL pública de tu API. Desde navegador, el servidor debe permitir el origen mediante CORS.

## Configuración

```ts
interface DomiBaseConfig {
  url: string;
  projectKey: string;
  options?: {
    timeout?: number;
    headers?: Record<string, string>;
    fetch?: typeof fetch;
  };
}
```

| Opción | Descripción |
| --- | --- |
| `timeout` | Milisegundos por petición, entre `1` y `600000`. |
| `headers` | Headers adicionales. `apikey` se deriva siempre de `projectKey` y no puede sobrescribirse. |
| `fetch` | Implementación inyectable para SSR, Node, tests o proxies. Si no hay `fetch` global, se usa `options.fetch`. |

El import no accede a `window`, así que es seguro en SSR/Node.

## Datos

```ts
const { data, error } = await db
  .from("contactos")
  .select("id,nombre")
  .eq("estado", "nuevo")
  .order("created_at", { ascending: false })
  .limit(10);
```

- `from(table)` selecciona la tabla.
- `select(columnas?)`: columnas separadas por coma; sin argumento devuelve todas.
- El query builder es **inmutable**: cada llamada devuelve un builder nuevo, por lo que puedes reutilizar uno base.

### Escritura

```ts
await db.from("contactos").insert({ nombre: "Ana", estado: "nuevo" });

await db.from("contactos").insert([
  { nombre: "Ana", estado: "nuevo" },
  { nombre: "Luis", estado: "nuevo" }
]);

await db
  .from("contactos")
  .update({ estado: "contactado" })
  .eq("id", 1);

await db
  .from("contactos")
  .delete()
  .eq("id", 1);
```

`insert` acepta de 1 a 100 filas. `update` y `delete` **requieren al menos un filtro**; si no, devuelven `FILTER_REQUIRED` sin hacer red.

Puedes pedir columnas en la respuesta de escrituras:

```ts
const { data } = await db
  .from("contactos")
  .insert({ nombre: "Ana" })
  .select("id,nombre");
```

### Filtros

```ts
db.from("contactos").eq("estado", "nuevo");
db.from("contactos").neq("estado", "archivado");
db.from("contactos").gt("precio", 100);
db.from("contactos").gte("precio", 100);
db.from("contactos").lt("precio", 500);
db.from("contactos").lte("precio", 500);
db.from("contactos").like("nombre", "Ana%");
db.from("contactos").ilike("nombre", "%ana%");
db.from("contactos").in("estado", ["nuevo", "contactado"]);
db.from("contactos").is("deleted_at", null);
db.from("contactos").is("activo", true);
```

### Orden y paginación

```ts
db.from("contactos").order("created_at", { ascending: false });

db.from("contactos").limit(20);

db.from("contactos").range(0, 19); // offset 0, 20 filas
```

### Fila única

```ts
const uno = await db
  .from("contactos")
  .select("id,nombre")
  .eq("id", 1)
  .single();

const quizasUno = await db
  .from("contactos")
  .select("id,nombre")
  .eq("email", "ana@example.com")
  .maybeSingle();
```

- `single()` devuelve error `SINGLE_ROW_ERROR` si hay 0 o más de 1 fila.
- `maybeSingle()` devuelve `{ data: null, error: null }` si hay 0 filas; también falla si hay más de 1.

### Timeout y abort

```ts
const controller = new AbortController();

const { data, error } = await db
  .from("contactos")
  .select("id")
  .abortSignal(controller.signal);

controller.abort();
```

También puedes fijar timeout global:

```ts
const db = createClient({
  url: "https://api.tudominio.com",
  projectKey: "db_public_xxx",
  options: { timeout: 5000 }
});
```

## Storage

Con el servidor en `DOMIBASE_ENABLE_STORAGE=true`, `db.storage` opera sobre buckets del proyecto (creados desde el panel o la Control API; el SDK no los crea):

```ts
await db.storage.from("documentos").upload("notas/hola.txt", file);
const { data } = await db.storage.from("documentos").list({ prefix: "notas/" });
const { data: blob } = await db.storage.from("documentos").download("notas/hola.txt");
await db.storage.from("documentos").move("notas/hola.txt", "archivo/hola.txt"); // { overwrite: true } opcional
await db.storage.from("documentos").remove(["archivo/hola.txt"]);
const { data: signed } = await db.storage.from("documentos").createSignedUrl("archivo/hola.txt", { expiresIn: 3600 });
```

- `upload(path, body)`: sube y sobrescribe si la ruta ya existe. `body` acepta `Blob`, `ArrayBuffer`/`ArrayBufferView` o `string`; `contentType` es opcional.
- `list({ prefix })`: metadatos de los objetos bajo un prefijo.
- `download(path)`: devuelve el contenido como `Blob`.
- `move(from, to)`: renombra **dentro del mismo bucket**; falla con 409 si el destino existe, salvo `{ overwrite: true }`. El nombre `move` queda reservado en la raíz del bucket.
- `remove(paths)`: elimina uno o varios objetos.
- `createSignedUrl(path, { expiresIn })`: URL temporal absoluta para leer ese objeto sin `apikey` (ver abajo).

### Permisos

El control es por bucket (público/privado) y rol de la petición — no hay políticas por objeto ni por usuario en esta versión:

- **Público:** lectura anónima (listar/descargar); todo lo demás exige usuario autenticado.
- **Privado:** todo exige usuario autenticado, salvo la lectura con URL firmada válida.

Para las operaciones autenticadas (incluido crear URLs firmadas, también en buckets públicos), pasa el Bearer del usuario final en `options.headers` (`Authorization: Bearer <accessToken>`). La clave pública por sí sola no concede escritura.

### URLs firmadas y URL por slug

Las URL firmadas que devuelve el SDK son absolutas, incluyen la caducidad y se abren sin `apikey` en cualquier navegador; al expirar dejan de servir. Si la petición sí trae una `apikey`, manda el proyecto de esa clave.

Para **ver** imágenes de un bucket público en un navegador (p. ej. un `<img>` de tienda) existe además la URL manual por slug `https://<api>/<proyecto>/storage/v1/<bucket>/<ruta>`: solo lectura, sin apikey, sin caducidad, y solo buckets públicos (en uno privado responde 404). El SDK no usa esa forma — sigue operando con `apikey` como en el resto de la API.

## Resultado y errores

```ts
interface DomiBaseResponse<T> {
  data: T | null;
  error: DomiBaseError | null;
  count?: number | null;
}

interface DomiBaseError {
  code: string;
  message: string;
  details?: string;
  hint?: string;
  status?: number;
}
```

Códigos propios del SDK: `TIMEOUT`, `ABORTED`, `NETWORK_ERROR`, `HTTP_ERROR`, `INVALID_RESPONSE`, `INVALID_CONFIG`, `FETCH_UNAVAILABLE`, `INVALID_QUERY`, `INVALID_ARGUMENT`, `FILTER_REQUIRED`, `SINGLE_ROW_ERROR`. El servidor puede devolver otros códigos, por ejemplo `FORBIDDEN`.

## Validación local

Antes de hacer red, el SDK valida:

| Límite | Valor |
| --- | --- |
| Columnas en `select` | 50 |
| Filtros | 10 |
| Valores en `in` | 100 |
| Columnas en `order` | 3 |
| `limit` | 1–1000 |
| `range` | máximo 1000 filas, offset hasta 1 000 000 |
| Filas en `insert` | 100 |
| Nombre de bucket (Storage) | 3–40 caracteres, `^[a-z0-9][a-z0-9-]*$`, sin guion final |
| Ruta de objeto (Storage) | ≤ 1024 caracteres, sin `..` |

Los identificadores se validan y codifican de forma segura. El SDK **no acepta SQL arbitrario** ni permite enviar `projectId`, rol SQL ni el nombre de la base: todo se resuelve en servidor.

## Seguridad

- Usa solo claves `db_public_...` en cliente/navegador.
- La clave pública identifica el proyecto; **no garantiza acceso**. El acceso real depende de GRANT y RLS en servidor.
- En Storage, la clave pública identifica el proyecto pero no concede escritura: subir, mover, borrar y firmar exigen usuario autenticado en el servidor.
- Nunca envíes `DOMIBASE_ADMIN_TOKEN`, claves `db_secret_...`, contraseñas ni headers administrativos desde el SDK.
- CORS no es seguridad: configura el backend para permitir solo los orígenes que correspondan.

## Resolución de problemas

| Síntoma | Causa probable |
| --- | --- |
| `INVALID_CONFIG` | `url` no absoluta o `projectKey` no empieza por `db_public_`. |
| `FETCH_UNAVAILABLE` | Entorno sin `fetch` global; inyecta `options.fetch`. |
| `TIMEOUT` | Servidor lento o `timeout` demasiado bajo. |
| `ABORTED` | `AbortSignal` cancelado o señal ya abortada. |
| `HTTP_ERROR` / `FORBIDDEN` | Clave inválida/revocada, tabla no expuesta o RLS denegado. |
| `404` en cualquier operación de Storage | Servidor sin `DOMIBASE_ENABLE_STORAGE=true` o bucket inexistente. |
| `FORBIDDEN` en Storage | Bucket privado sin usuario autenticado (falta el Bearer), o escritura anónima. |
| Petición desde navegador bloqueada | Falta CORS en el backend. |
| `localhost` no responde en producción | La URL apunta a la máquina del consumidor, no al servidor. |
| `require()` falla | El paquete es ESM; usa `import`. |
| `npm i @domibase/client` instala una versión inesperada | Revisa `npm view @domibase/client dist-tags`; fija `@0.3.1`. |

## Desarrollo del paquete

```bash
npm test          # compila TypeScript y ejecuta node --test
npm run build     # solo compila
npm pack --dry-run
```

En PowerShell, si la política bloquea `npm.ps1`, usa `cmd /c npm ...`.

## Superficie latente (opcional)

Algunos módulos del SDK están conservados en el paquete pero **apagados por defecto**. Para activarlos, pon el flag de entorno:

```dotenv
DOMIBASE_ENABLE_LEGACY_MODULES=true
```

### Efecto del flag:

- `false` (predicado): las rutas legacy (`/functions/v1`, `/realtime/v1`) no están mapeadas y devuelven `404`. Los métodos deferred fallarán con `NETWORK_ERROR` / `RLS_DENIED`. (Storage responde a su propio flag: `DOMIBASE_ENABLE_STORAGE`.)
- `true`: se activan las rutas legacy y los métodos `client.functions`, `client.realtime` funcionan como se documenta en sus archivos respectivos (`deferred/functions.ts`, `deferred/realtime.ts`).

### Auth (no incluida en el paquete)

El Runtime de DomiBase soporta autenticación de usuarios finales mediante `/auth/v1` y la Control API administra usuarios, roles y permisos por proyecto. **El paquete npm `@domibase/client` no expone esos métodos**: el código histórico vive en `deferred/auth.ts` y no se exporta desde `src/index.ts`.

Si tu integración necesita sesiones de usuario, hoy debes consumir `/auth/v1` directamente desde tu servidor. No esperes `signUp`, `signInWithPassword`, `signOut`, `refreshSession`, `getSession`, `setSession` ni `onAuthStateChange` en `createClient`.

## Licencia

MIT.
