# DomiBase · ejemplo Astro

Ejemplo SSR real que consume la API Runtime de DomiBase con el SDK local del repo
(`@domibase/client`, enlazado con `file:../../packages/client`). Inserta, lista, actualiza y elimina
contactos en PostgreSQL mediante la clave pública del proyecto. La página `/diagnostico` comprueba en
vivo el aislamiento entre proyectos y el rechazo de claves inválidas, revocadas y ausentes. La página
`/storage` demuestra File Storage (list, upload, download, move, remove y URLs firmadas) sobre el
bucket existente `aislamiento-demo` del segundo proyecto.

> **Alcance:** `createClient`, `from`, el query builder y `db.storage`. El SDK no incluye
> `auth`, `realtime` ni `functions` como API pública; el ejemplo de storage registra un usuario
> demo efímero en el servidor (solo en memoria) para ejecutar las operaciones autenticadas.

- Astro 7 con `@astrojs/node` en modo `standalone` y `output: "server"`.
- Sin Supabase, GoTrue ni PostgREST.
- Sin credenciales administrativas en el navegador ni en el bundle cliente.
- Variables de entorno declaradas con `astro:env/server` (`access: "secret"`).

## Requisitos

1. Stack Docker local (`docker compose up -d --build` desde la raíz: `domibase-postgres`, `domibase-api` y `domibase-admin`) o, en modo clásico, solo PostgreSQL en Docker (`domibase-postgres`, `127.0.0.1:5433`).
2. API DomiBase accesible en `http://localhost:5080`.
3. SDK local compilado (`npm --prefix packages/client run build`): el ejemplo enlaza el paquete
   local del repo, sin pasar por el registry.

## Puesta en marcha

Desde la raíz del repositorio:

```powershell
# 1. API en una terminal
dotnet run --project backend/src/DomiBase.Api

# 2. Preparar proyectos, tabla/RLS, claves y .env del ejemplo
node scripts/dev/phase-06-demo.mjs
```

El script:

- crea o reutiliza `paneles-solares` y `aislamiento-demo`, y espera su estado `Ready`;
- crea una clave pública por proyecto y revoca una clave adicional para la prueba de revocación;
- crea `public.contactos` con RLS y políticas de demo en la base de cada proyecto;
- siembra una fila distinta por proyecto;
- escribe `examples/astro-example/.env` sin imprimir secretos;
- verifica CRUD, aislamiento y rechazo de claves con el SDK.

Después:

```powershell
cd examples/astro-example
cmd /c npm install
cmd /c npm run dev
```

Abrir <http://localhost:4325> para el CRUD, <http://localhost:4325/diagnostico> para las
comprobaciones de seguridad en vivo y <http://localhost:4325/storage> para el ejemplo de
almacenamiento. El puerto 4325 se fija en `astro.config.mjs` porque el 4321
por defecto puede estar ocupado por otra aplicación local.

## Storage

La página `/storage` trabaja sobre el bucket **ya existente** `aislamiento-demo` del segundo
proyecto (no lo crea ni cambia sus permisos). Para ver imágenes reales, siembra capturas locales
con el script de desarrollo (lee las credenciales de propietario del `.env` raíz solo en el
proceso, sin imprimirlas, y sube por la Control API):

```powershell
cmd /c npm run seed:storage                                # 10 capturas más recientes
cmd /c npm run seed:storage -- --count 25 --dir "C:\ruta"  # opciones: --dir, --count, --bucket, --slug
```

Por defecto lee `C:\Users\<usuario>\OneDrive\Imágenes\Capturas de pantalla`, filtra
PNG/JPG/WebP de ≤ 10 MB y ordena por nombre descendente (las capturas llevan la fecha en el
nombre). Después, `/storage` lista el bucket, muestra cada imagen con URL firmada recién
generada, y permite subir, descargar, mover, borrar (uno o varios) y compartir URLs firmadas.
La sección «URL directa sin firma» muestra la URL directa: en un bucket privado devuelve 403;
incluye la clave **pública** en la URL, algo seguro por diseño (nunca una secreta). La misma
sección enlaza también la **URL pública por slug** (`/{proyecto}/storage/v1/…`), sin apikey y
sin caducidad, solo válida para leer objetos de buckets públicos (en uno privado responde 404).

## Tienda

La página `/tienda` muestra el flujo completo de una tienda demo sobre el mismo proyecto y
bucket de Storage:

1. **Catálogo (vista cliente):** 5 productos al azar en cada visita (barajado en servidor),
   con foto principal servida por URL firmada. Debajo, una tarjeta compara con la **URL directa
   (`?apikey=`)** para la misma foto: permanente y sin caducidad, viable porque el bucket es
   público (en uno privado devolvería 403). La misma tarjeta muestra también la **URL por slug**
   (`/{proyecto}/storage/v1/…`), sin apikey, para copiar en cualquier navegador.
2. **Producto destacado (vista cliente):** imagen principal grande + miniaturas de sus 5 fotos;
   clic en una miniatura cambia la principal.
3. **Cargar un producto (vista administrador, solo demo local):** sube 1–5 fotos al bucket
   (`tienda/<uuid>/…`) y después inserta la fila en la tabla `productos` con las rutas en la
   columna `imagenes` (jsonb). Debajo, la tabla de productos registrados permite ver y eliminar
   (borra fila e imágenes).

La tabla se crea y se siembra con `npm run seed:tienda` (mismo patrón SQL por `docker exec psql`
que `phase-06-demo.mjs`): crea `public.productos` con RLS y políticas anónimas permisivas **solo
para la demo**, y siembra 7 productos reutilizando objetos que ya existen en el bucket
(1 destacado con 5 imágenes y 6 con 1). Las políticas reales de una tienda deberían restringir
escritura a roles autenticados, no al anónimo.

## Scripts

| Script | Uso |
|---|---|
| `npm run dev` | Arranca Astro en modo desarrollo. |
| `npm run build` | Genera el servidor `standalone` en `dist/`. |
| `npm run check` | Ejecuta `astro check`. |
| `npm run start` | Ejecuta el build con `.env` (`node --env-file-if-exists=.env`). |
| `npm run seed:storage` | Siembra capturas locales en el bucket `aislamiento-demo` (ver §Storage). |
| `npm run seed:tienda` | Crea la tabla `productos` y siembra la tienda demo (ver §Tienda). |

La dependencia `@domibase/client` apunta al paquete local del repo
(`file:../../packages/client`); compila el SDK con `npm --prefix packages/client run build`
antes de arrancar el ejemplo si cambias el SDK.

## Variables

`.env.example` documenta las variables. `scripts/dev/phase-06-demo.mjs` genera el `.env` real:

| Variable | Uso |
|---|---|
| `DOMIBASE_API_URL` | URL del Runtime (`http://localhost:5080`). |
| `DOMIBASE_PROJECT_KEY` | Clave `db_public_` del proyecto principal. |
| `DOMIBASE_PROJECT_KEY_B` | Clave del segundo proyecto para la prueba de aislamiento. |
| `DOMIBASE_REVOKED_PROJECT_KEY` | Clave ya revocada para demostrar el rechazo. |
| `DOMIBASE_PROJECT_NAME` / `_B` | Nombres mostrados en la interfaz. |

Nunca uses el prefijo `PUBLIC_` en estas variables: las claves deben permanecer en el servidor.

## Diseño y seguridad

- El formulario usa POST + redirección 303 (patrón PRG) y validación en servidor además de la
  validación nativa del navegador.
- `security.checkOrigin` de Astro está activo para rechazar envíos de formulario cruzados.
- Cabeceras `X-Frame-Options`, `X-Content-Type-Options`, `Referrer-Policy`, `Cache-Control:
  no-store` y CSP en producción.
- Tabla semántica con `caption`, encabezados `scope="col"` y consultas de contenedor para ocultar
  columnas secundarias en espacios estrechos.
- Los mensajes de error del Runtime se muestran sin SQL, secretos ni detalles internos.
- Las políticas RLS de `contactos` son deliberadamente permisivas para el rol anónimo **solo para
  esta demo**. En un proyecto real se restringen por fila y operación.

## Limitaciones

- El ejemplo cubre datos y almacenamiento; no hay login de usuarios finales como producto (el
  storage usa un usuario demo efímero registrado en servidor solo con fines de ejemplo), ni
  realtime ni funciones.
- No hay panel de administración ni creación de tablas desde la interfaz.
- El rate limit del Runtime se mide por proyecto (P1.4) y puede afectar a pruebas muy intensivas; se
  ajusta solo desde la Control Plane con `PATCH /api/v1/projects/{id}/rate-limit`. Las claves
  inválidas o ausentes se limitan por IP con los defaults globales.
