import {
  createClient,
  DomiBaseError,
  type DomiBaseClient,
  type DomiBaseResponse,
  type Row,
  type StorageObject
} from "@domibase/client";
import {
  DOMIBASE_API_URL,
  DOMIBASE_PROJECT_KEY,
  DOMIBASE_PROJECT_KEY_B,
  DOMIBASE_PROJECT_NAME,
  DOMIBASE_PROJECT_NAME_B,
  DOMIBASE_REVOKED_PROJECT_KEY
} from "astro:env/server";

/** Demo table. All identifiers are still validated server-side by the Runtime. */
export const CONTACTS_TABLE = "contactos";

export const CONTACT_COLUMNS = "id,nombre,email,estado,notas,created_at";

export const CONTACT_ESTADOS = ["nuevo", "contactado", "cliente", "archivado"] as const;

export type ContactoEstado = (typeof CONTACT_ESTADOS)[number];

export interface Contacto extends Row {
  id: string;
  nombre: string;
  email: string | null;
  estado: string;
  notas: string | null;
  created_at: string;
}

export type ProjectKind = "primary" | "secondary";

export const apiUrl = DOMIBASE_API_URL;

export const primaryProject = {
  key: "primary" as const,
  name: DOMIBASE_PROJECT_NAME
};

export const secondaryProject = DOMIBASE_PROJECT_KEY_B
  ? {
      key: "secondary" as const,
      name: DOMIBASE_PROJECT_NAME_B
    }
  : null;

export const revokedProjectKey = DOMIBASE_REVOKED_PROJECT_KEY;

const clients = new Map<ProjectKind, DomiBaseClient>();

/**
 * Server-only client factory. Keys come from astro:env/server and are never rendered,
 * serialized into page props or included in a client bundle.
 */
export function projectClient(kind: ProjectKind): DomiBaseClient | null {
  const projectKey = kind === "primary" ? DOMIBASE_PROJECT_KEY : DOMIBASE_PROJECT_KEY_B;

  if (!projectKey) {
    return null;
  }

  const existing = clients.get(kind);
  if (existing) {
    return existing;
  }

  const client = createClient({ url: DOMIBASE_API_URL, projectKey });
  clients.set(kind, client);
  return client;
}

export async function listContacts(
  kind: ProjectKind = "primary"
): Promise<DomiBaseResponse<Contacto[]>> {
  const client = projectClient(kind);
  if (!client) {
    return { data: null, error: null, count: null };
  }

  return client
    .from<Contacto>(CONTACTS_TABLE)
    .select(CONTACT_COLUMNS)
    .order("created_at", { ascending: false })
    .limit(50);
}

export interface NewContactInput {
  nombre: string;
  email: string | null;
  estado: ContactoEstado;
  notas: string | null;
}

export async function createContact(
  input: NewContactInput
): Promise<DomiBaseResponse<Contacto>> {
  const client = requireProjectClient("primary");

  const row: Partial<Contacto> = {
    nombre: input.nombre,
    estado: input.estado
  };

  if (input.email !== null) {
    row.email = input.email;
  }

  if (input.notas !== null) {
    row.notas = input.notas;
  }

  return client
    .from<Contacto>(CONTACTS_TABLE)
    .insert(row)
    .select(CONTACT_COLUMNS)
    .single();
}

export async function updateContactEstado(
  id: string,
  estado: ContactoEstado
): Promise<DomiBaseResponse<Contacto[]>> {
  return requireProjectClient("primary")
    .from<Contacto>(CONTACTS_TABLE)
    .update({ estado })
    .eq("id", id)
    .select("id,estado")
    .limit(1);
}

export async function deleteContact(id: string): Promise<DomiBaseResponse<Contacto[]>> {
  return requireProjectClient("primary")
    .from<Contacto>(CONTACTS_TABLE)
    .delete()
    .eq("id", id)
    .select("id")
    .limit(1);
}

/** Bucket used by the /storage example (already existing in the secondary project). */
export const STORAGE_BUCKET = "aislamiento-demo";

/** Slug of the project that owns STORAGE_BUCKET (same name, different concept). */
export const STORAGE_PROJECT_SLUG = "aislamiento-demo";

/**
 * Storage writes (upload/move/remove/sign) and private reads require an
 * authenticated end user. This example registers an ephemeral demo user against
 * the secondary project and caches its token in memory — server-side only. It
 * demonstrates the SDK flow without owner credentials in the example.
 */
let cachedStorageClient: DomiBaseClient | null = null;
let storageClientPromise: Promise<DomiBaseClient | null> | null = null;

export function storageConfigured(): boolean {
  return Boolean(DOMIBASE_PROJECT_KEY_B);
}

async function registerStorageDemoUser(projectKey: string): Promise<string> {
  const password = `${crypto.randomUUID()}${crypto.randomUUID()}`.replaceAll("-", "");
  let response: Response;
  try {
    response = await fetch(`${DOMIBASE_API_URL}/auth/v1/register`, {
      method: "POST",
      headers: { "Content-Type": "application/json", apikey: projectKey },
      body: JSON.stringify({
        email: `storage-demo-${Date.now()}-${crypto.randomUUID().slice(0, 8)}@example.test`,
        password
      })
    });
  } catch (error) {
    const code =
      error instanceof Error && "cause" in error &&
      typeof (error.cause as { code?: unknown })?.code === "string"
        ? (error.cause as { code: string }).code
        : "sin conexión";
    throw new Error(`No se pudo contactar la API al registrar el usuario demo (${code}).`);
  }

  if (!response.ok) {
    throw new Error(`No se pudo registrar el usuario demo de storage (${response.status}).`);
  }

  const payload = (await response.json()) as { data?: { accessToken?: unknown } };
  const token = payload.data?.accessToken;
  if (typeof token !== "string" || token.length === 0) {
    throw new Error("El registro demo de storage no devolvió un token.");
  }

  return token;
}

async function ensureStorageClient(): Promise<DomiBaseClient | null> {
  if (cachedStorageClient) {
    return cachedStorageClient;
  }

  // Memoize the in-flight registration: parallel callers (e.g. signing every
  // gallery image at once) must share one registration, not race several.
  if (!storageClientPromise) {
    const projectKey = DOMIBASE_PROJECT_KEY_B;
    if (!projectKey) {
      return null;
    }

    storageClientPromise = registerStorageDemoUser(projectKey)
      .then((token) => {
        cachedStorageClient = createClient({
          url: DOMIBASE_API_URL,
          projectKey,
          options: { headers: { Authorization: `Bearer ${token}` } }
        });
        return cachedStorageClient;
      })
      .catch((error: unknown) => {
        storageClientPromise = null;
        throw error;
      });
  }

  return storageClientPromise;
}

async function withStorageClient<T>(
  operation: (client: DomiBaseClient) => Promise<DomiBaseResponse<T>>
): Promise<DomiBaseResponse<T>> {
  let client = await ensureStorageClient();
  if (!client) {
    return {
      data: null,
      error: new DomiBaseError({
        code: "CONFIGURATION",
        message: "El proyecto secundario (DOMIBASE_PROJECT_KEY_B) no está configurado."
      }),
      count: null
    };
  }

  let result = await operation(client);
  if (result.error && (result.error.code === "INVALID_TOKEN" || result.error.status === 401)) {
    cachedStorageClient = null;
    storageClientPromise = null;
    client = await ensureStorageClient();
    if (client) {
      result = await operation(client);
    }
  }

  return result;
}

export function listStorageObjects(prefix?: string): Promise<DomiBaseResponse<StorageObject[]>> {
  return withStorageClient((client) =>
    client.storage.from(STORAGE_BUCKET).list(prefix ? { prefix } : undefined)
  );
}

export function uploadStorageObject(
  path: string,
  bytes: Uint8Array,
  contentType: string
): Promise<DomiBaseResponse<StorageObject>> {
  return withStorageClient((client) =>
    client.storage.from(STORAGE_BUCKET).upload(path, bytes, { contentType })
  );
}

export function downloadStorageObject(path: string): Promise<DomiBaseResponse<Blob>> {
  return withStorageClient((client) => client.storage.from(STORAGE_BUCKET).download(path));
}

export function moveStorageObject(
  from: string,
  to: string,
  overwrite: boolean
): Promise<DomiBaseResponse<StorageObject>> {
  return withStorageClient((client) =>
    client.storage.from(STORAGE_BUCKET).move(from, to, { overwrite })
  );
}

export function removeStorageObjects(paths: string[]): Promise<DomiBaseResponse<boolean>> {
  return withStorageClient((client) => client.storage.from(STORAGE_BUCKET).remove(paths));
}

export function createStorageSignedUrl(
  path: string,
  expiresIn = 3600
): Promise<DomiBaseResponse<{ url: string }>> {
  return withStorageClient((client) =>
    client.storage.from(STORAGE_BUCKET).createSignedUrl(path, { expiresIn })
  );
}

/** Direct (unsigned) Runtime URL — only works for reads on public buckets. */
export function directStorageUrl(path: string): string {
  const encoded = path.split("/").map((segment) => encodeURIComponent(segment)).join("/");
  const key = DOMIBASE_PROJECT_KEY_B ? `?apikey=${DOMIBASE_PROJECT_KEY_B}` : "";
  return `${DOMIBASE_API_URL}/storage/v1/${STORAGE_BUCKET}/${encoded}${key}`;
}

/**
 * Public slug URL: same object, addressed by project slug instead of API key.
 * Read-only and only for public buckets (private ones answer 404).
 */
export function slugStorageUrl(path: string): string {
  const encoded = path.split("/").map((segment) => encodeURIComponent(segment)).join("/");
  return `${DOMIBASE_API_URL}/${STORAGE_PROJECT_SLUG}/storage/v1/${STORAGE_BUCKET}/${encoded}`;
}

/** Demo store table (secondary project, same as the storage bucket). */
export const PRODUCTOS_TABLE = "productos";

export const PRODUCTO_COLUMNS = "id,nombre,descripcion,precio,imagenes,creado_en";

export interface Producto extends Row {
  id: string;
  nombre: string;
  descripcion: string | null;
  precio: string | number;
  imagenes: string[];
  creado_en: string;
}

/** The Runtime returns jsonb as raw JSON text; normalize it to a real string array. */
function normalizeImagenes(value: unknown): string[] {
  if (Array.isArray(value)) {
    return value.filter((item): item is string => typeof item === "string");
  }
  if (typeof value === "string" && value.trim().length > 0) {
    try {
      const parsed: unknown = JSON.parse(value);
      return Array.isArray(parsed)
        ? parsed.filter((item): item is string => typeof item === "string")
        : [];
    } catch {
      return [];
    }
  }
  return [];
}

function normalizeProducto(product: Producto): Producto {
  return { ...product, imagenes: normalizeImagenes(product.imagenes) };
}

export async function listProducts(): Promise<DomiBaseResponse<Producto[]>> {
  const result = await requireProjectClient("secondary")
    .from<Producto>(PRODUCTOS_TABLE)
    .select(PRODUCTO_COLUMNS)
    .order("creado_en", { ascending: false })
    .limit(50);

  return {
    ...result,
    data: result.data ? result.data.map(normalizeProducto) : null
  };
}

export interface NewProductInput {
  nombre: string;
  descripcion: string | null;
  precio: number;
  imagenes: string[];
}

export async function createProduct(
  input: NewProductInput
): Promise<DomiBaseResponse<Producto>> {
  const row: Partial<Producto> = {
    nombre: input.nombre,
    descripcion: input.descripcion,
    precio: input.precio,
    imagenes: input.imagenes
  };

  const result = await requireProjectClient("secondary")
    .from<Producto>(PRODUCTOS_TABLE)
    .insert(row)
    .select(PRODUCTO_COLUMNS)
    .single();

  return {
    ...result,
    data: result.data ? normalizeProducto(result.data) : null
  };
}

export function deleteProduct(id: string): PromiseLike<DomiBaseResponse<Producto[]>> {
  return requireProjectClient("secondary")
    .from<Producto>(PRODUCTOS_TABLE)
    .delete()
    .eq("id", id)
    .select("id");
}

/** Short, secret-free description suitable for the page. */
export function describeError(error: DomiBaseError | null): string {
  if (!error) {
    return "Error desconocido.";
  }

  return `${error.code}: ${error.message}`;
}

export function statusRoute(error: DomiBaseError | null): string {
  if (!error) {
    return "unexpected";
  }

  if (error.code === "FORBIDDEN" || error.code === "PROJECT_NOT_READY") {
    return "not_allowed";
  }

  if (
    error.code === "DATABASE_UNAVAILABLE" ||
    error.code === "PROJECT_UNAVAILABLE" ||
    error.code === "DATABASE_ERROR" ||
    error.code === "INTERNAL_ERROR"
  ) {
    return "unavailable";
  }

  if (error.code === "INVALID_API_KEY" || error.code === "MISSING_API_KEY") {
    return "configuration";
  }

  return "unexpected";
}

function requireProjectClient(kind: ProjectKind): DomiBaseClient {
  const client = projectClient(kind);
  if (!client) {
    throw new Error(`Project '${kind}' is not configured. Run scripts/dev/phase-06-demo.mjs first.`);
  }

  return client;
}
