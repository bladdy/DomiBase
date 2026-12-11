// Seeds the demo store: creates public.productos (RLS, anon policies like the
// contactos demo) in the `aislamiento-demo` project database and inserts demo
// products whose images reuse objects that already exist in the
// `aislamiento-demo` storage bucket. Idempotent for the seeded product names.
// Owner credentials are read from the repository root .env and never printed.
// Usage: node scripts/seed-tienda.mjs [--slug <project-slug>] [--bucket <name>]
import { spawnSync } from "node:child_process";
import { readFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

const scriptDir = path.dirname(fileURLToPath(import.meta.url));
const exampleDir = path.resolve(scriptDir, "..");
const repoRoot = path.resolve(exampleDir, "..", "..");

const args = process.argv.slice(2);
function argValue(name, fallback) {
  const index = args.indexOf(name);
  return index >= 0 && args[index + 1] ? args[index + 1] : fallback;
}

const projectSlug = argValue("--slug", "aislamiento-demo");
const bucketName = argValue("--bucket", "aislamiento-demo");
const postgresContainer = process.env.DOMIBASE_POSTGRES_CONTAINER ?? "domibase-postgres";

async function readEnvFile(filePath) {
  const values = {};
  let text;
  try {
    text = await readFile(filePath, "utf8");
  } catch {
    return values;
  }
  for (const line of text.split(/\r?\n/)) {
    const match = line.match(/^\s*([^#=]+)=(.*)$/);
    if (match) {
      values[match[1].trim()] = match[2].trim().replace(/^"|"$/g, "");
    }
  }
  return values;
}

const rootEnv = await readEnvFile(path.join(repoRoot, ".env"));
const exampleEnv = await readEnvFile(path.join(exampleDir, ".env"));
const apiUrl = (exampleEnv.DOMIBASE_API_URL ?? rootEnv.DOMIBASE_API_URL ?? "http://127.0.0.1:5080").replace(/\/+$/, "");
const username = rootEnv.DOMIBASE_ADMIN_USERNAME;
const password = rootEnv.DOMIBASE_ADMIN_PASSWORD;
const postgresUser = rootEnv.POSTGRES_USER;
if (!username || !password || !postgresUser) {
  throw new Error("Faltan DOMIBASE_ADMIN_USERNAME/PASSWORD o POSTGRES_USER en el .env de la raíz del repo.");
}

const login = await fetch(`${apiUrl}/admin/v1/login`, {
  method: "POST",
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify({ username, password })
});
if (!login.ok) {
  throw new Error(`Login de propietario rechazado (HTTP ${login.status}).`);
}
const { token } = await login.json();
const headers = { "X-DomiBase-Admin-Token": token };

const projects = await (await fetch(`${apiUrl}/api/v1/projects`, { headers })).json();
const project = projects.find((candidate) => candidate.slug === projectSlug);
if (!project) {
  throw new Error(`No existe el proyecto '${projectSlug}' en la Control Plane.`);
}

const buckets = await (
  await fetch(`${apiUrl}/api/v1/projects/${project.id}/buckets`, { headers })
).json();
const bucket = buckets.find((candidate) => candidate.name === bucketName);
if (!bucket) {
  throw new Error(`No existe el bucket '${bucketName}'. Créalo primero en el panel.`);
}

const objects = await (
  await fetch(`${apiUrl}/api/v1/projects/${project.id}/buckets/${bucket.id}/objects`, { headers })
).json();
const pool = objects.map((obj) => obj.path).filter((p) => !p.includes("'"));
if (pool.length === 0) {
  throw new Error(`El bucket '${bucketName}' no tiene objetos reutilizables. Siembra imágenes primero (seed:storage).`);
}

// Fisher-Yates: cada ejecución asigna imágenes al azar (con reutilización si el pool es corto).
for (let i = pool.length - 1; i > 0; i -= 1) {
  const j = Math.floor(Math.random() * (i + 1));
  [pool[i], pool[j]] = [pool[j], pool[i]];
}
const pick = (index) => pool[index % pool.length];

const FEATURED = {
  nombre: "Set de oficina completo",
  descripcion: "El conjunto de demo con cinco fotos: escritorio, luz y accesorios desde distintos ángulos.",
  precio: 249.99,
  imagenes: [0, 1, 2, 3, 4].map(pick)
};

const SINGLES = [
  { nombre: "Lámpara de escritorio", descripcion: "Luz cálida regulable para estudiar o trabajar.", precio: 39.95 },
  { nombre: "Mochila urbana", descripcion: "Compartimento para portátil y bolsillos antirrobo.", precio: 59.9 },
  { nombre: "Auriculares inalámbricos", descripcion: "Cancelación de ruido y estuche de carga rápida.", precio: 79.99 },
  { nombre: "Teclado mecánico", descripcion: "Interruptores intercambiables y retroiluminación.", precio: 69.5 },
  { nombre: "Silla ergonómica", descripcion: "Respaldo de malla y soporte lumbar ajustable.", precio: 189.0 },
  { nombre: "Botella térmica", descripcion: "Un litro, mantiene la temperatura 24 horas.", precio: 19.95 }
].map((product, index) => ({ ...product, imagenes: [pick(index + 5)] }));

const seedNames = [FEATURED, ...SINGLES].map((p) => p.nombre);
for (const value of [...seedNames, FEATURED.descripcion, ...SINGLES.map((p) => p.descripcion)]) {
  assertSingleQuoteFree(value);
}
for (const p of [...FEATURED.imagenes, ...SINGLES.flatMap((s) => s.imagenes)]) {
  assertSingleQuoteFree(p);
}

function assertSingleQuoteFree(value) {
  if (value.includes("'")) {
    throw new Error(`Literal no apto para SQL de siembra (contiene comilla simple): ${value}`);
  }
}

const databaseName = `domibase_${projectSlug.replaceAll("-", "_")}`;
const ownerRole = `${databaseName}_owner`;
const anonymousRole = `${databaseName}_anon`;

const inserts = [FEATURED, ...SINGLES]
  .map(
    (p) =>
      `INSERT INTO public.productos (nombre, descripcion, precio, imagenes) VALUES ('${p.nombre}', '${p.descripcion}', ${p.precio}, '${JSON.stringify(p.imagenes)}'::jsonb);`
  )
  .join("\n");

const sql = `
SET ROLE "${ownerRole}";

CREATE TABLE IF NOT EXISTS public.productos (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    nombre text NOT NULL,
    descripcion text,
    precio numeric NOT NULL DEFAULT 0,
    imagenes jsonb NOT NULL DEFAULT '[]'::jsonb,
    creado_en timestamptz NOT NULL DEFAULT now()
);

ALTER TABLE public.productos ENABLE ROW LEVEL SECURITY;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.productos TO "${anonymousRole}";

DROP POLICY IF EXISTS productos_select ON public.productos;
CREATE POLICY productos_select ON public.productos FOR SELECT TO "${anonymousRole}" USING (true);

DROP POLICY IF EXISTS productos_insert ON public.productos;
CREATE POLICY productos_insert ON public.productos FOR INSERT TO "${anonymousRole}" WITH CHECK (true);

DROP POLICY IF EXISTS productos_update ON public.productos;
CREATE POLICY productos_update ON public.productos FOR UPDATE TO "${anonymousRole}" USING (true) WITH CHECK (true);

DROP POLICY IF EXISTS productos_delete ON public.productos;
CREATE POLICY productos_delete ON public.productos FOR DELETE TO "${anonymousRole}" USING (true);

DELETE FROM public.productos WHERE nombre IN (${seedNames.map((n) => `'${n}'`).join(", ")});

${inserts}

RESET ROLE;
`;

const result = spawnSync(
  "docker",
  ["exec", "-i", postgresContainer, "psql", "-v", "ON_ERROR_STOP=1", "-U", postgresUser, "-d", databaseName],
  { input: sql, encoding: "utf8" }
);

if (result.status !== 0) {
  const detail = (result.stderr || result.stdout || "sin salida").trim().split("\n").slice(0, 3).join(" ");
  throw new Error(`No se pudo preparar la tabla productos: ${detail}`);
}

console.log(`PASS tabla public.productos lista en ${databaseName} (RLS + políticas anon de demo)`);
console.log(`PASS ${SINGLES.length + 1} productos sembrados (destacado con ${FEATURED.imagenes.length} imágenes)`);
console.log("Seed de tienda completo.");
