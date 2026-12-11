// Seeds the existing `aislamiento-demo` bucket with the most recent screenshots
// from a local folder, through the Control Plane (owner session). Owner
// credentials are read from the repository root .env and never printed.
// Usage: npm run seed:storage -- [--dir <path>] [--count <n>] [--bucket <name>] [--slug <project-slug>]
import { readFile, readdir, stat } from "node:fs/promises";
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

const screenshotsDir = argValue(
  "--dir",
  process.env.SCREENSHOTS_DIR ?? "C:\\Users\\bladd\\OneDrive\\Imágenes\\Capturas de pantalla"
);
const count = Number.parseInt(argValue("--count", "10"), 10);
const bucketName = argValue("--bucket", "aislamiento-demo");
const projectSlug = argValue("--slug", "aislamiento-demo");
const MAX_BYTES = 10 * 1024 * 1024;
const CONTENT_TYPES = new Map([
  [".png", "image/png"],
  [".jpg", "image/jpeg"],
  [".jpeg", "image/jpeg"],
  [".webp", "image/webp"],
  [".gif", "image/gif"]
]);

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
      values[match[1].trim()] = match[2].trim();
    }
  }
  return values;
}

const rootEnv = await readEnvFile(path.join(repoRoot, ".env"));
const exampleEnv = await readEnvFile(path.join(exampleDir, ".env"));
const apiUrl = (exampleEnv.DOMIBASE_API_URL ?? rootEnv.DOMIBASE_API_URL ?? "http://127.0.0.1:5080").replace(/\/+$/, "");
const username = rootEnv.DOMIBASE_ADMIN_USERNAME;
const password = rootEnv.DOMIBASE_ADMIN_PASSWORD;
if (!username || !password) {
  throw new Error("Faltan DOMIBASE_ADMIN_USERNAME/PASSWORD en el .env de la raíz del repo.");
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

const entries = await readdir(screenshotsDir);
const candidates = [];
for (const name of entries) {
  const extension = path.extname(name).toLowerCase();
  if (!CONTENT_TYPES.has(extension)) continue;
  const fullPath = path.join(screenshotsDir, name);
  const info = await stat(fullPath);
  if (!info.isFile() || info.size === 0 || info.size > MAX_BYTES) continue;
  candidates.push({ name, fullPath, size: info.size, contentType: CONTENT_TYPES.get(extension) });
}

// Screenshot names embed the timestamp, so descending name order = most recent first.
candidates.sort((a, b) => b.name.localeCompare(a.name));
const selected = candidates.slice(0, Number.isFinite(count) && count > 0 ? count : 10);

let uploaded = 0;
for (const file of selected) {
  const bytes = await readFile(file.fullPath);
  const objectPath = file.name
    .split("/")
    .map((segment) => encodeURIComponent(segment))
    .join("/");
  const response = await fetch(
    `${apiUrl}/api/v1/projects/${project.id}/buckets/${bucket.id}/objects/${objectPath}`,
    {
      method: "POST",
      headers: { ...headers, "Content-Type": file.contentType },
      body: bytes
    }
  );
  if (!response.ok) {
    throw new Error(`No se pudo subir '${file.name}' (HTTP ${response.status}).`);
  }
  uploaded += 1;
  console.log(`PASS ${file.name}`);
}

console.log(`Seed completo: ${uploaded} objetos en el bucket '${bucketName}' (proyecto ${projectSlug}).`);
