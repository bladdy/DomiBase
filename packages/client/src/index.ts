/**
 * Public SDK surface: project-scoped data access plus Storage.
 * Additional modules remain in the package for later phases but are not part of the
 * supported API and are not advertised in the documentation.
 */
export { createClient } from "./client.js";
export type { DomiBaseClient } from "./client.js";
export { DomiBaseError } from "./errors.js";
export type { DomiBaseErrorShape } from "./errors.js";
export type { QueryBuilder } from "./query-builder.js";
export type {
  SignedUrl,
  StorageBucketClient,
  StorageClient,
  StorageListOptions,
  StorageMoveOptions,
  StorageObject,
  StorageRemoveOptions,
  StorageSignedUrlOptions,
  StorageUploadOptions
} from "./storage.js";
export type {
  DomiBaseClientOptions,
  DomiBaseConfig,
  DomiBaseResponse,
  FilterValue,
  OrderOptions,
  Row,
  AuthSession
} from "./types.js";