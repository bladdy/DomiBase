import type { DomiBaseError } from "./errors.js";

/** A UUID v4 value, used for user IDs, role IDs, permission IDs, etc. */
export type Guid = string;

/** A value the SDK can serialize into a Runtime filter. */
export type FilterValue = string | number | boolean | Date;

/** A row is intentionally open: the project schema is defined in PostgreSQL. */
export type Row = Record<string, unknown>;

/** Order options for query building. */
export interface OrderOptions {
  /** Defaults to true. */
  ascending?: boolean;
}

/** Client options for customizing SDK behavior. */
export interface DomiBaseClientOptions {
  /** Request timeout in milliseconds. */
  timeout?: number;
  /** Extra HTTP headers. `apikey` is always derived from `projectKey`. */
  headers?: Record<string, string>;
  /** Injectable fetch implementation for tests, proxies or non-standard runtimes. */
  fetch?: typeof fetch;
}

/** Runtime API base URL, for example `http://localhost:5080`. */
export interface DomiBaseConfig {
  /** Runtime API base URL, for example `http://localhost:5080`. */
  url: string;
  /** Public project key: `db_public_...`. */
  projectKey: string;
  options?: DomiBaseClientOptions;
}

/** Runtime response envelope. */
export interface DomiBaseResponse<T> {
  data: T | null;
  error: DomiBaseError | null;
  count?: number | null;
}

/** OAuth/session data returned from auth endpoints. */
export interface AuthSession {
  accessToken: string;
  refreshToken: string;
  expiresAt: string;
  user: {
    id: string;
    email: string;
    createdAt: string;
  } | null;
}