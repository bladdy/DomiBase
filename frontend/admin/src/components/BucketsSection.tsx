import { useCallback, useEffect, useState, type FormEvent } from "react";
import {
  ControlApiError,
  type Bucket,
  type ControlClient,
  type Project,
  type StorageObjectItem
} from "../lib/control-client";
import { errorText, formatDate, shortId } from "../lib/format";
import { ConfirmDialog } from "./ConfirmDialog";
import { Notice } from "./Notice";

interface BucketsSectionProps {
  readonly client: ControlClient;
  readonly project: Project | null;
}

const BUCKET_NAME_PATTERN = /^[a-z0-9](?:[a-z0-9-]{0,38}[a-z0-9])?$/;

function formatBytes(size: number): string {
  if (!Number.isFinite(size) || size < 0) return "—";
  if (size < 1024) return `${size} B`;
  if (size < 1024 * 1024) return `${(size / 1024).toFixed(1)} KiB`;
  return `${(size / (1024 * 1024)).toFixed(1)} MiB`;
}

function isStorageDisabled(error: unknown): boolean {
  return error instanceof ControlApiError && error.status === 404;
}

export function BucketsSection({ client, project }: BucketsSectionProps) {
  const projectId = project?.id ?? null;

  const [buckets, setBuckets] = useState<Bucket[]>([]);
  const [bucketsLoading, setBucketsLoading] = useState(false);
  const [bucketsError, setBucketsError] = useState<string | null>(null);
  const [storageDisabled, setStorageDisabled] = useState(false);

  const [selectedBucketId, setSelectedBucketId] = useState<string | null>(null);
  const [objects, setObjects] = useState<StorageObjectItem[]>([]);
  const [objectsLoading, setObjectsLoading] = useState(false);
  const [objectsError, setObjectsError] = useState<string | null>(null);
  const [prefixDraft, setPrefixDraft] = useState("");
  const [prefix, setPrefix] = useState("");

  const [showCreate, setShowCreate] = useState(false);
  const [newBucketName, setNewBucketName] = useState("");
  const [newBucketPublic, setNewBucketPublic] = useState(false);
  const [createError, setCreateError] = useState<string | null>(null);

  const [uploadPath, setUploadPath] = useState("");
  const [uploadFile, setUploadFile] = useState<File | null>(null);
  const [uploadError, setUploadError] = useState<string | null>(null);
  const [uploadResetKey, setUploadResetKey] = useState(0);

  const [busy, setBusy] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [signed, setSigned] = useState<{ readonly path: string; readonly url: string } | null>(null);
  const [pendingDeleteBucket, setPendingDeleteBucket] = useState<Bucket | null>(null);
  const [pendingDeleteObject, setPendingDeleteObject] = useState<StorageObjectItem | null>(null);

  const loadBuckets = useCallback(async () => {
    if (!projectId) return;
    setBucketsLoading(true);
    setBucketsError(null);
    try {
      const list = await client.listBuckets(projectId);
      setBuckets(list);
      setStorageDisabled(false);
      setSelectedBucketId((current) =>
        current !== null && list.some((bucket) => bucket.id === current) ? current : null
      );
    } catch (error) {
      if (isStorageDisabled(error)) {
        setStorageDisabled(true);
        setBuckets([]);
        return;
      }
      setBucketsError(errorText(error));
    } finally {
      setBucketsLoading(false);
    }
  }, [client, projectId]);

  useEffect(() => {
    void loadBuckets();
  }, [loadBuckets]);

  const loadObjects = useCallback(async () => {
    if (!projectId || !selectedBucketId) {
      setObjects([]);
      return;
    }
    setObjectsLoading(true);
    setObjectsError(null);
    try {
      setObjects(await client.listObjects(projectId, selectedBucketId, prefix || undefined));
    } catch (error) {
      setObjectsError(errorText(error));
    } finally {
      setObjectsLoading(false);
    }
  }, [client, projectId, selectedBucketId, prefix]);

  useEffect(() => {
    void loadObjects();
  }, [loadObjects]);

  const selectedBucket = buckets.find((bucket) => bucket.id === selectedBucketId) ?? null;
  const signedAbsoluteUrl = signed ? client.absoluteStorageUrl(signed.url) : null;

  async function handleCreateBucket(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!projectId) return;
    const name = newBucketName.trim().toLowerCase();
    if (!BUCKET_NAME_PATTERN.test(name)) {
      setCreateError("El nombre debe tener entre 1 y 40 caracteres, solo letras minúsculas, dígitos y guiones, y no empezar ni terminar en guion.");
      return;
    }
    setBusy("create-bucket");
    setCreateError(null);
    setNotice(null);
    try {
      const created = await client.createBucket(projectId, { name, publicAccess: newBucketPublic });
      setNewBucketName("");
      setNewBucketPublic(false);
      setShowCreate(false);
      await loadBuckets();
      setSelectedBucketId(created.id);
      setNotice(`Bucket «${created.name}» creado.`);
    } catch (error) {
      setCreateError(errorText(error));
    } finally {
      setBusy(null);
    }
  }

  async function confirmDeleteBucket() {
    if (!projectId || !pendingDeleteBucket) return;
    setBusy("delete-bucket");
    setNotice(null);
    try {
      await client.deleteBucket(projectId, pendingDeleteBucket.id);
      setPendingDeleteBucket(null);
      if (selectedBucketId === pendingDeleteBucket.id) {
        setSelectedBucketId(null);
        setSigned(null);
      }
      await loadBuckets();
      setNotice("Bucket eliminado, incluidos sus archivos.");
    } catch (error) {
      setBucketsError(errorText(error));
    } finally {
      setBusy(null);
    }
  }

  function handleFileChosen(file: File | null) {
    setUploadFile(file);
    setUploadError(null);
    if (file && uploadPath.trim() === "") {
      setUploadPath(file.name);
    }
  }

  async function handleUpload(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!projectId || !selectedBucket) return;
    const path = uploadPath.trim().replaceAll("\\", "/").replace(/^\/+/, "");
    if (!uploadFile) {
      setUploadError("Elige un archivo para subir.");
      return;
    }
    if (path === "" || path.includes("..")) {
      setUploadError("La ruta del objeto no es válida.");
      return;
    }
    setBusy("upload-object");
    setUploadError(null);
    setNotice(null);
    try {
      await client.uploadObject(projectId, selectedBucket.id, path, uploadFile, uploadFile.type || undefined);
      setUploadFile(null);
      setUploadPath("");
      setUploadResetKey((key) => key + 1);
      await loadObjects();
      setNotice(`«${path}» subido a ${selectedBucket.name}.`);
    } catch (error) {
      setUploadError(errorText(error));
    } finally {
      setBusy(null);
    }
  }

  async function downloadObject(obj: StorageObjectItem) {
    if (!projectId || !selectedBucket) return;
    setBusy(`download:${obj.id}`);
    setNotice(null);
    try {
      const blob = await client.downloadObject(projectId, selectedBucket.id, obj.path);
      const url = URL.createObjectURL(blob);
      const anchor = document.createElement("a");
      anchor.href = url;
      anchor.download = obj.path.split("/").pop() ?? obj.path;
      document.body.appendChild(anchor);
      anchor.click();
      anchor.remove();
      URL.revokeObjectURL(url);
    } catch (error) {
      setObjectsError(errorText(error));
    } finally {
      setBusy(null);
    }
  }

  async function confirmDeleteObject() {
    if (!projectId || !selectedBucket || !pendingDeleteObject) return;
    setBusy("delete-object");
    setNotice(null);
    try {
      await client.deleteObject(projectId, selectedBucket.id, pendingDeleteObject.path);
      setPendingDeleteObject(null);
      if (signed?.path === pendingDeleteObject.path) setSigned(null);
      await loadObjects();
      setNotice(`«${pendingDeleteObject.path}» eliminado.`);
    } catch (error) {
      setObjectsError(errorText(error));
    } finally {
      setBusy(null);
    }
  }

  async function signObject(obj: StorageObjectItem) {
    if (!projectId || !selectedBucket) return;
    setBusy(`sign:${obj.id}`);
    setNotice(null);
    try {
      const result = await client.createSignedObjectUrl(projectId, selectedBucket.id, obj.path);
      setSigned({ path: obj.path, url: result.url });
    } catch (error) {
      setObjectsError(errorText(error));
    } finally {
      setBusy(null);
    }
  }

  return (
    <section className="leaf__content" aria-labelledby="buckets-heading">
      <div className="leaf__toolbar">
        <div>
          <h2 id="buckets-heading" className="leaf__title">Almacenamiento</h2>
          <p className="leaf__subtitle">
            {project ? `${project.slug} · buckets y objetos` : "Selecciona un proyecto en el cuaderno."}
          </p>
        </div>
        {project && !storageDisabled ? (
          <button
            type="button"
            className="button button--small"
            onClick={() => {
              setShowCreate((current) => !current);
              setCreateError(null);
            }}
          >
            {showCreate ? "Cancelar" : "Nuevo bucket"}
          </button>
        ) : null}
      </div>

      {!project ? <Notice title="Sin proyecto seleccionado">Abre la división Proyectos y elige uno.</Notice> : null}

      {storageDisabled ? (
        <Notice tone="error" title="Almacenamiento no habilitado">
          El servidor no tiene activado Storage (<code>DOMIBASE_ENABLE_STORAGE=true</code>). Actívalo y reinicia la API para gestionar buckets desde el panel.
        </Notice>
      ) : null}

      {notice ? <Notice title="Hecho">{notice}</Notice> : null}
      {bucketsError ? <Notice tone="error" title="No se pudieron cargar los buckets">{bucketsError}</Notice> : null}

      {showCreate && project ? (
        <form className="field" onSubmit={(event) => void handleCreateBucket(event)}>
          <div className="field__row">
            <label htmlFor="new-bucket-name">Nombre del bucket</label>
            <input
              id="new-bucket-name"
              value={newBucketName}
              onChange={(event) => setNewBucketName(event.target.value)}
              placeholder="documentos"
              maxLength={40}
              spellCheck={false}
            />
            <button type="submit" className="button button--primary button--small" disabled={busy !== null}>
              {busy === "create-bucket" ? "Creando…" : "Crear bucket"}
            </button>
          </div>
          <label className="field--check">
            <input
              type="checkbox"
              checked={newBucketPublic}
              onChange={(event) => setNewBucketPublic(event.target.checked)}
            />
            Bucket público (lectura anónima vía Runtime; la escritura siempre requiere autenticación)
          </label>
          {createError ? <Notice tone="error" title="No se pudo crear el bucket">{createError}</Notice> : null}
        </form>
      ) : null}

      {project && !storageDisabled ? (
        bucketsLoading ? (
          <p className="loading" role="status">Leyendo buckets…</p>
        ) : buckets.length === 0 ? (
          <div className="empty">
            <p className="empty__title">Sin buckets registrados.</p>
            <p>Crea el primero con «Nuevo bucket». Los objetos se guardan como archivos del proyecto y los metadatos en la base de control.</p>
          </div>
        ) : (
          <div className="table-wrap" role="region" tabIndex={0} aria-labelledby="buckets-table-caption">
            <table className="data-table">
              <caption id="buckets-table-caption" className="sr-only">Buckets del proyecto seleccionado</caption>
              <thead>
                <tr>
                  <th scope="col">Nombre</th>
                  <th scope="col">Acceso</th>
                  <th scope="col">Creado</th>
                  <th scope="col">Identificador</th>
                  <th scope="col">Acciones</th>
                </tr>
              </thead>
              <tbody>
                {buckets.map((bucket) => (
                  <tr key={bucket.id}>
                    <td data-label="Nombre"><span className="mono strong">{bucket.name}</span></td>
                    <td data-label="Acceso">
                      <span className={`access ${bucket.publicAccess ? "access--public" : ""}`}>
                        {bucket.publicAccess ? "Público" : "Privado"}
                      </span>
                    </td>
                    <td data-label="Creado" className="mono">{formatDate(bucket.createdAt)}</td>
                    <td data-label="Identificador"><span className="mono" title={bucket.id}>{shortId(bucket.id)}</span></td>
                    <td data-label="Acciones">
                      <div className="row-actions">
                        <button
                          type="button"
                          className="button button--ghost button--small"
                          aria-pressed={selectedBucketId === bucket.id}
                          onClick={() => {
                            setSelectedBucketId(bucket.id);
                            setSigned(null);
                            setObjectsError(null);
                          }}
                        >
                          {selectedBucketId === bucket.id ? "Objetos abiertos" : "Ver objetos"}
                        </button>
                        <button
                          type="button"
                          className="button button--danger button--small"
                          disabled={busy !== null}
                          aria-label={`Eliminar bucket ${bucket.name}`}
                          onClick={() => setPendingDeleteBucket(bucket)}
                        >
                          Eliminar
                        </button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )
      ) : null}

      {selectedBucket ? (
        <section aria-labelledby="objects-heading">
          <div className="leaf__toolbar">
            <div>
              <h3 id="objects-heading" className="leaf__title">Objetos de {selectedBucket.name}</h3>
              <p className="leaf__subtitle">
                {selectedBucket.publicAccess ? "Bucket público" : "Bucket privado"} · gestión como propietario
              </p>
            </div>
          </div>

          {signed && signedAbsoluteUrl ? (
            <Notice title={`URL firmada para ${signed.path}`}>
              <span className="mono">{signedAbsoluteUrl}</span>
              <br />
              <a href={signedAbsoluteUrl} target="_blank" rel="noreferrer noopener">Abrir en el navegador</a>
              {" "}· no requiere <code>apikey</code>; válida 1 hora.
            </Notice>
          ) : null}
          {objectsError ? <Notice tone="error" title="No se pudieron cargar los objetos">{objectsError}</Notice> : null}

          <form
            className="field"
            onSubmit={(event) => {
              event.preventDefault();
              setPrefix(prefixDraft.trim());
            }}
          >
            <div className="field__row">
              <label htmlFor="objects-prefix">Prefijo</label>
              <input
                id="objects-prefix"
                value={prefixDraft}
                onChange={(event) => setPrefixDraft(event.target.value)}
                placeholder="carpeta/"
                spellCheck={false}
              />
              <button type="submit" className="button button--small">Filtrar</button>
            </div>
          </form>

          <form className="field" onSubmit={(event) => void handleUpload(event)}>
            <div className="field__row">
              <label htmlFor="upload-file">Archivo</label>
              <input
                key={uploadResetKey}
                id="upload-file"
                type="file"
                onChange={(event) => handleFileChosen(event.target.files?.[0] ?? null)}
              />
            </div>
            <div className="field__row">
              <label htmlFor="upload-path">Ruta destino</label>
              <input
                id="upload-path"
                value={uploadPath}
                onChange={(event) => setUploadPath(event.target.value)}
                placeholder="documentos/informe.pdf"
                spellCheck={false}
              />
              <button type="submit" className="button button--primary button--small" disabled={busy !== null || !uploadFile}>
                {busy === "upload-object" ? "Subiendo…" : "Subir"}
              </button>
            </div>
            {uploadError ? <Notice tone="error" title="No se pudo subir el archivo">{uploadError}</Notice> : null}
          </form>

          {objectsLoading ? (
            <p className="loading" role="status">Leyendo objetos…</p>
          ) : objects.length === 0 ? (
            <p className="empty-inline">Este bucket no tiene objetos{prefix ? ` con el prefijo «${prefix}»` : ""}.</p>
          ) : (
            <div className="table-wrap" role="region" tabIndex={0} aria-labelledby="objects-table-caption">
              <table className="data-table">
                <caption id="objects-table-caption" className="sr-only">Objetos de {selectedBucket.name}</caption>
                <thead>
                  <tr>
                    <th scope="col">Ruta</th>
                    <th scope="col">Tipo</th>
                    <th scope="col">Tamaño</th>
                    <th scope="col">Creado</th>
                    <th scope="col">Acciones</th>
                  </tr>
                </thead>
                <tbody>
                  {objects.map((obj) => (
                    <tr key={obj.id}>
                      <td data-label="Ruta"><span className="mono strong">{obj.path}</span></td>
                      <td data-label="Tipo"><span className="mono">{obj.contentType ?? "—"}</span></td>
                      <td data-label="Tamaño" className="mono">{formatBytes(obj.size)}</td>
                      <td data-label="Creado" className="mono">{formatDate(obj.createdAt)}</td>
                      <td data-label="Acciones">
                        <div className="row-actions">
                          <button
                            type="button"
                            className="button button--ghost button--small"
                            disabled={busy !== null}
                            onClick={() => void downloadObject(obj)}
                          >
                            {busy === `download:${obj.id}` ? "Descargando…" : "Descargar"}
                          </button>
                          <button
                            type="button"
                            className="button button--ghost button--small"
                            disabled={busy !== null}
                            onClick={() => void signObject(obj)}
                          >
                            {busy === `sign:${obj.id}` ? "Firmando…" : "URL firmada"}
                          </button>
                          <button
                            type="button"
                            className="button button--danger button--small"
                            disabled={busy !== null}
                            aria-label={`Eliminar objeto ${obj.path}`}
                            onClick={() => setPendingDeleteObject(obj)}
                          >
                            Eliminar
                          </button>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>
      ) : null}

      <ConfirmDialog
        open={pendingDeleteBucket !== null}
        title="Eliminar bucket"
        confirmLabel="Eliminar bucket"
        busy={busy === "delete-bucket"}
        onClose={() => setPendingDeleteBucket(null)}
        onConfirm={() => void confirmDeleteBucket()}
      >
        <p>
          Se eliminarán el bucket <span className="mono">{pendingDeleteBucket?.name}</span>, sus metadatos y
          todos sus archivos. Esta acción no se puede deshacer.
        </p>
      </ConfirmDialog>

      <ConfirmDialog
        open={pendingDeleteObject !== null}
        title="Eliminar objeto"
        confirmLabel="Eliminar objeto"
        busy={busy === "delete-object"}
        onClose={() => setPendingDeleteObject(null)}
        onConfirm={() => void confirmDeleteObject()}
      >
        <p>
          Se eliminará <span className="mono">{pendingDeleteObject?.path}</span> de{" "}
          <span className="mono">{selectedBucket?.name}</span>, incluidos sus bytes.
        </p>
      </ConfirmDialog>
    </section>
  );
}
