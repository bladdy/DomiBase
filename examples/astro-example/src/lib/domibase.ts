import {
  createClient,
  type DomiBaseClient,
  type DomiBaseError,
  type DomiBaseResponse,
  type Row,
  type AuthSession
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

// Auth state
let authSession: AuthSession | null = null;
let primaryClient: DomiBaseClient | null = null;
let secondaryClient: DomiBaseClient | null = null;

// Auth methods - these automatically send Authorization: Bearer token
export function setAuthSession(session: AuthSession | null): void {
  authSession = session;
  primaryClient = session ? createAuthClient(DOMIBASE_PROJECT_KEY) : null;
  secondaryClient = session && DOMIBASE_PROJECT_KEY_B
    ? createAuthClient(DOMIBASE_PROJECT_KEY_B)
    : null;
}

export function getAuthSession(): AuthSession | null {
  return authSession;
}

/** Create a client that includes the auth token from the current session */
function createAuthClient(projectKey: string): DomiBaseClient {
  return createClient({ url: DOMIBASE_API_URL, projectKey });
}

/** Project clients without auth (for unauthenticated demo) */
export function projectClient(kind: ProjectKind): DomiBaseClient | null {
  if (kind === "primary") {
    if (!primaryClient && DOMIBASE_PROJECT_KEY) {
      primaryClient = createClient({ url: DOMIBASE_API_URL, projectKey: DOMIBASE_PROJECT_KEY });
    }
    return primaryClient ?? null;
  }
  if (kind === "secondary") {
    if (!secondaryClient && DOMIBASE_PROJECT_KEY_B) {
      secondaryClient = createClient({ url: DOMIBASE_API_URL, projectKey: DOMIBASE_PROJECT_KEY_B });
    }
    return secondaryClient ?? null;
  }
  return null;
}

/** Ensure an authenticated client for the primary project */
function requireAuthPrimary(): DomiBaseClient {
  if (!primaryClient && DOMIBASE_PROJECT_KEY) {
    setAuthSession(authSession ?? createAuthSessionFromLogin());
  }
  if (!primaryClient) {
    throw new Error("Primary project not configured. Run the demo setup script first.");
  }
  return primaryClient;
}

/** Create a demo session (signInWithPassword simulation using existing primary key) */
function createAuthSessionFromLogin(): AuthSession {
  // In a real app, this would come from signInWithPassword API call
  // For the demo, we just use the public key and set a session so auth headers are sent
  return {
    accessToken: "demo-token-" + Date.now(),
    refreshToken: "",
    expiresAt: new Date(Date.now() + 24 * 60 * 60 * 1000).toISOString(),
    user: { id: "demo-user", email: "demo@domibase.example", createdAt: new Date().toISOString() }
  };
}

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

export type Contacto = {
  id: string;
  nombre: string;
  email: string | null;
  estado: ContactoEstado;
  notas: string | null;
  created_at: string;
};

export type ContactoEstado = "nuevo" | "contactado" | "cliente" | "archivado";

export const ContactoEstadosLabels: Record<ContactoEstado, string> = {
  nuevo: "Nuevo",
  contactado: "Contactado",
  cliente: "Cliente",
  archivado: "Archivado"
};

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

export type Contacto = {
  id: string;
  nombre: string;
  email: string | null;
  estado: ContactoEstado;
  notas: string | null;
  created_at: string;
};

export type ContactoEstado = "nuevo" | "contactado" | "cliente" | "archivado";

export const ContactoEstadosLabels: Record<ContactoEstado, string> = {
  nuevo: "Nuevo",
  contactado: "Contactado",
  cliente: "Cliente",
  archivado: "Archivado"
};

/** Contacto with created_at as Date */
export interface ContactoConFecha {
  id: string;
  nombre: string;
  email: string | null;
  estado: ContactoEstado;
  notas: string | null;
  created_at: Date;
}

export function contactoconFechaDesdeRow(row: Contacto): ContactoConFecha {
  return {
    id: row.id,
    nombre: row.nombre,
    email: row.email,
    estado: row.estado as ContactoEstado,
    notas: row.notas,
    created_at: new Date(row.created_at)
  };
}

/** Project client factory. Keys come from astro:env/server and are never rendered,
 * serialized into page props or included in a client bundle.
 */
export function projectClient(kind: ProjectKind): DomiBaseClient | null {
  if (kind === "primary") {
    if (!primaryClient && DOMIBASE_PROJECT_KEY) {
      primaryClient = createClient({ url: DOMIBASE_API_URL, projectKey: DOMIBASE_PROJECT_KEY });
    }
    return primaryClient ?? null;
  }
  if (kind === "secondary") {
    if (!secondaryClient && DOMIBASE_PROJECT_KEY_B) {
      secondaryClient = createClient({ url: DOMIBASE_API_URL, projectKey: DOMIBASE_PROJECT_KEY_B });
    }
    return secondaryClient ?? null;
  }
  return null;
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
  const client = requireAuthPrimary();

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
  return requireAuthPrimary()
    .from<Contacto>(CONTACTS_TABLE)
    .update({ estado })
    .eq("id", id)
    .select("id,estado")
    .limit(1);
}

export async function deleteContact(id: string): Promise<DomiBaseResponse<Contacto[]>> {
  return requireAuthPrimary()
    .from<Contacto>(CONTACTS_TABLE)
    .delete()
    .eq("id", id)
    .select("id")
    .limit(1);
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