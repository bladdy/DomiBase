import { useEffect, useState } from "react";
import type {
  AppliedMigration,
  ControlClient,
  Project,
  ProjectBackup,
  SchemaFunction,
  SchemaIndex,
  SchemaTable,
  SchemaTrigger
} from "../lib/control-client";
import { errorText } from "../lib/format";
import { BackupsSection } from "./BackupsSection";
import { ConfirmDialog } from "./ConfirmDialog";
import { MigrationSection } from "./MigrationSection";
import { Notice } from "./Notice";
import { PoliciesSection } from "./PoliciesSection";

type DatabaseTab = "tables" | "functions" | "triggers" | "indexes" | "policies" | "backups" | "migrations";

interface DatabaseSectionProps {
  readonly client: ControlClient;
  readonly project: Project | null;
}

type PendingDelete =
  | { kind: "table"; name: string }
  | { kind: "index"; table: string; name: string }
  | { kind: "trigger"; table: string; name: string };

const FUNCTION_TEMPLATE = `CREATE OR REPLACE FUNCTION public.mi_funcion()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
  -- lógica aquí
  RETURN NEW;
END;
$$;`;

const TRIGGER_TEMPLATE = `CREATE TRIGGER mi_trigger
BEFORE INSERT ON public.mi_tabla
FOR EACH ROW
EXECUTE FUNCTION public.mi_funcion();`;

export function DatabaseSection({ client, project }: DatabaseSectionProps) {
  const [tab, setTab] = useState<DatabaseTab>("tables");
  const [tables, setTables] = useState<SchemaTable[]>([]);
  const [functions, setFunctions] = useState<SchemaFunction[]>([]);
  const [indexes, setIndexes] = useState<SchemaIndex[]>([]);
  const [triggers, setTriggers] = useState<SchemaTrigger[]>([]);
  const [backups, setBackups] = useState<ProjectBackup[]>([]);
  const [migrations, setMigrations] = useState<AppliedMigration[]>([]);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [pendingDelete, setPendingDelete] = useState<PendingDelete | null>(null);

  const [newTable, setNewTable] = useState("");
  const [renameFrom, setRenameFrom] = useState("");
  const [renameTo, setRenameTo] = useState("");
  const [indexTable, setIndexTable] = useState("");
  const [indexName, setIndexName] = useState("");
  const [indexCols, setIndexCols] = useState("");
  const [indexUnique, setIndexUnique] = useState(false);
  const [copiedDrop, setCopiedDrop] = useState<string | null>(null);

  const projectId = project?.id ?? null;
  const ready = project?.status === "Ready";

  async function load() {
    if (!projectId || !ready) return;
    setLoading(true);
    setError(null);
    try {
      const [t, f, i, tr, b, m] = await Promise.all([
        client.listSchemaTables(projectId),
        client.listSchemaFunctions(projectId),
        client.listSchemaIndexes(projectId),
        client.listSchemaTriggers(projectId),
        client.listBackups(projectId),
        client.listMigrations(projectId)
      ]);
      setTables(t); setFunctions(f); setIndexes(i); setTriggers(tr); setBackups(b); setMigrations(m);
      if (!renameFrom && t[0]) setRenameFrom(t[0].name);
      if (!indexTable && t[0]) setIndexTable(t[0].name);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => { void load(); }, [projectId, ready]);
  useEffect(() => { setError(null); setNotice(null); }, [tab, projectId]);

  async function run(action: () => Promise<void>, success: string) {
    setBusy(true); setError(null); setNotice(null);
    try { await action(); setNotice(success); await load(); }
    catch (err) { setError(errorText(err)); }
    finally { setBusy(false); }
  }

  async function copyText(value: string, success: string, key?: string) {
    try {
      await navigator.clipboard.writeText(value);
      setError(null);
      if (key) {
        setCopiedDrop(key);
        window.setTimeout(() => setCopiedDrop((current) => (current === key ? null : current)), 1500);
      }
      setNotice(success);
    } catch {
      setError("No se pudo copiar al portapapeles.");
    }
  }

  async function confirmDelete() {
    if (!project || !pendingDelete) return;
    const pending = pendingDelete;
    setPendingDelete(null);
    if (pending.kind === "table") {
      await run(() => client.dropTable(project.id, pending.name).then(() => undefined), `Tabla ${pending.name} eliminada.`);
      return;
    }
    if (pending.kind === "index") {
      await run(() => client.dropIndex(project.id, pending.table, pending.name).then(() => undefined), `Índice ${pending.name} eliminado.`);
      return;
    }
    await run(() => client.dropTrigger(project.id, pending.table, pending.name).then(() => undefined), `Trigger ${pending.name} eliminado.`);
  }

  const tabs: { id: DatabaseTab; label: string }[] = [
    { id: "tables", label: "Tablas" },
    { id: "functions", label: "Functions" },
    { id: "triggers", label: "Triggers" },
    { id: "indexes", label: "Indexes" },
    { id: "policies", label: "Policies" },
    { id: "backups", label: "Backups" },
    { id: "migrations", label: "Migrations" }
  ];

  return (
    <section className="leaf__content" aria-labelledby="db-heading">
      <div className="leaf__toolbar">
        <div>
          <h2 id="db-heading" className="leaf__title">Base de datos</h2>
          <p className="leaf__subtitle">{project ? `${project.slug} · catálogo y administración` : "Selecciona un proyecto."}</p>
        </div>
      </div>
      {!project ? <Notice title="Sin proyecto seleccionado">Abre la sección Proyectos y elige uno.</Notice> : null}
      {project && !ready ? <Notice title="Proyecto no disponible">La base debe estar en estado <code>Ready</code>.</Notice> : null}
      {ready && project ? (
        <>
          <div className="row-actions" style={{ marginBottom: "0.75rem", flexWrap: "wrap" }}>
            {tabs.map((t) => (
              <button key={t.id} type="button" className={`button button--ghost button--small${tab === t.id ? " is-active" : ""}`} onClick={() => setTab(t.id)} aria-pressed={tab === t.id}>{t.label}</button>
            ))}
            <button type="button" className="button button--ghost button--small" onClick={() => void load()} disabled={loading || busy}>{loading ? "Cargando…" : "Actualizar"}</button>
          </div>
          {error ? <Notice tone="error" title="Error">{error}</Notice> : null}
          {notice ? <p className="sql-meta" role="status">{notice}</p> : null}

          {tab === "tables" && (
            <>
              <div className="form" style={{ marginBottom: "0.75rem" }}>
                <div className="field"><label htmlFor="db-new-table">Nueva tabla</label><input id="db-new-table" className="mono" value={newTable} onChange={(e) => setNewTable(e.target.value)} placeholder="clientes" /></div>
                <button type="button" className="button button--primary button--small" disabled={busy || !newTable.trim()} onClick={() => void run(() => client.createTable(project.id, { name: newTable.trim(), columns: [{ name: "id", type: "bigint", nullable: false, primaryKey: true, identity: true }] }).then(() => { setNewTable(""); }), "Tabla creada (columna id bigint identity).")}>Crear tabla</button>
              </div>
              <div className="form" style={{ marginBottom: "0.75rem" }}>
                <div className="field"><label htmlFor="db-rename-from">Tabla</label><select id="db-rename-from" value={renameFrom} onChange={(e) => setRenameFrom(e.target.value)}>{tables.map((t) => <option key={t.name} value={t.name}>{t.name}</option>)}</select></div>
                <div className="field"><label htmlFor="db-rename-to">Nuevo nombre</label><input id="db-rename-to" className="mono" value={renameTo} onChange={(e) => setRenameTo(e.target.value)} placeholder="nuevo_nombre" /></div>
                <button type="button" className="button button--ghost button--small" disabled={busy || !renameFrom || !renameTo.trim()} onClick={() => void run(() => client.renameTable(project.id, renameFrom, renameTo.trim()).then(() => { setRenameTo(""); }), "Tabla renombrada.")}>Renombrar</button>
              </div>
              <div className="table-wrap"><table className="data-table data-table--dense"><thead><tr><th>Nombre</th><th>Acciones</th></tr></thead><tbody>
                {tables.length === 0 ? <tr><td className="muted" colSpan={2}>Sin tablas en public.</td></tr> : tables.map((t) => <tr key={t.name}><td className="mono strong">{t.name}</td><td><button type="button" className="button button--danger button--small" disabled={busy} onClick={() => setPendingDelete({ kind: "table", name: t.name })}>Eliminar</button></td></tr>)}
              </tbody></table></div>
              <p className="muted" style={{ marginTop: "0.5rem" }}>La tabla nueva se crea con <code>id bigint generated always as identity primary key</code>. Para columnas y registros usa Table Editor; para DDL avanzado, SQL.</p>
            </>
          )}

          {tab === "functions" && (
            <>
              <div className="row-actions" style={{ marginBottom: "0.75rem" }}>
                <p className="muted" style={{ margin: 0 }}>Las funciones PostgreSQL se crean/editan con SQL (<code>CREATE OR REPLACE FUNCTION</code>).</p>
                <button type="button" className="button button--ghost button--small" onClick={() => void copyText(FUNCTION_TEMPLATE, "Plantilla de función copiada. Pégala en SQL y ajústala.")}>Copiar plantilla</button>
              </div>
              <div className="table-wrap"><table className="data-table data-table--dense"><thead><tr><th>Nombre</th><th>Argumentos</th><th>Retorno</th><th>Acciones</th></tr></thead><tbody>
                {functions.length === 0 ? <tr><td className="muted" colSpan={4}>Sin funciones definidas por el usuario en public.</td></tr> : functions.map((f) => {
                  const key = `${f.name}(${f.arguments})`;
                  const copied = copiedDrop === key;
                  const drop = `DROP FUNCTION IF EXISTS public.${f.name}(${f.arguments || ""});`;
                  return (
                    <tr key={key}>
                      <td className="mono strong">{f.name}</td>
                      <td className="mono">{f.arguments || "-"}</td>
                      <td className="mono">{f.returnType}</td>
                      <td>
                        <button type="button" className={`button button--ghost button--small${copied ? " is-active" : ""}`} onClick={() => void copyText(drop, `SQL copiado: ${drop}`, key)} aria-pressed={copied}>
                          {copied ? "Copiado" : "Copiar DROP"}
                        </button>
                      </td>
                    </tr>
                  );
                })}
              </tbody></table></div>
            </>
          )}

          {tab === "triggers" && (
            <>
              <div className="row-actions" style={{ marginBottom: "0.75rem" }}>
                <p className="muted" style={{ margin: 0 }}>Crea/edita triggers desde SQL. Aquí puedes eliminarlos con confirmación.</p>
                <button type="button" className="button button--ghost button--small" onClick={() => void copyText(TRIGGER_TEMPLATE, "Plantilla de trigger copiada. Pégala en SQL y ajústala.")}>Copiar plantilla</button>
              </div>
              <div className="table-wrap"><table className="data-table data-table--dense"><thead><tr><th>Tabla</th><th>Nombre</th><th>Timing</th><th>Eventos</th><th>Función</th><th>Estado</th><th>Acciones</th></tr></thead><tbody>
                {triggers.length === 0 ? <tr><td className="muted" colSpan={7}>Sin triggers en public.</td></tr> : triggers.map((t) => <tr key={`${t.table}.${t.name}`}><td className="mono">{t.table}</td><td className="mono strong">{t.name}</td><td>{t.timing}</td><td className="mono">{t.events || "-"}</td><td className="mono">{t.function}</td><td>{t.enabled ? "enabled" : "disabled"}</td><td><button type="button" className="button button--danger button--small" disabled={busy} onClick={() => setPendingDelete({ kind: "trigger", table: t.table, name: t.name })}>Eliminar</button></td></tr>)}
              </tbody></table></div>
            </>
          )}

          {tab === "indexes" && (
            <>
              <div className="form" style={{ marginBottom: "0.75rem" }}>
                <div className="field"><label htmlFor="db-idx-table">Tabla</label><select id="db-idx-table" value={indexTable} onChange={(e) => setIndexTable(e.target.value)}>{tables.map((t) => <option key={t.name} value={t.name}>{t.name}</option>)}</select></div>
                <div className="field"><label htmlFor="db-idx-name">Nombre</label><input id="db-idx-name" className="mono" value={indexName} onChange={(e) => setIndexName(e.target.value)} placeholder="idx_tabla_col" /></div>
                <div className="field"><label htmlFor="db-idx-cols">Columnas (coma)</label><input id="db-idx-cols" className="mono" value={indexCols} onChange={(e) => setIndexCols(e.target.value)} placeholder="col1,col2" /></div>
                <label className="field field--check"><span>Único</span><span className="check-row"><input type="checkbox" checked={indexUnique} onChange={(e) => setIndexUnique(e.target.checked)} /> Índice único</span></label>
                <button type="button" className="button button--primary button--small" disabled={busy || !indexTable || !indexName.trim() || !indexCols.trim()} onClick={() => void run(() => client.createIndex(project.id, indexTable, { name: indexName.trim(), columns: indexCols.split(",").map((s) => s.trim()).filter(Boolean), unique: indexUnique }).then(() => { setIndexName(""); setIndexCols(""); setIndexUnique(false); }), "Índice creado.")}>Crear índice</button>
              </div>
              <div className="table-wrap"><table className="data-table data-table--dense"><thead><tr><th>Tabla</th><th>Nombre</th><th>Tipo</th><th>Definición</th><th>Acciones</th></tr></thead><tbody>
                {indexes.length === 0 ? <tr><td className="muted" colSpan={5}>Sin índices en public.</td></tr> : indexes.map((i) => <tr key={`${i.table}.${i.name}`}><td className="mono">{i.table}</td><td className="mono strong">{i.name}</td><td>{i.primary ? "PRIMARY" : i.unique ? "UNIQUE" : "INDEX"}</td><td className="mono">{i.definition}</td><td>{i.primary ? <span className="muted">PK</span> : <button type="button" className="button button--danger button--small" disabled={busy} onClick={() => setPendingDelete({ kind: "index", table: i.table, name: i.name })}>Eliminar</button>}</td></tr>)}
              </tbody></table></div>
              <p className="muted" style={{ marginTop: "0.5rem" }}>Para editar un índice: elimínalo y créalo de nuevo.</p>
            </>
          )}

          {tab === "policies" && <PoliciesSection client={client} project={project} tables={tables} loadingTables={loading} tablesError={error} />}

          {tab === "backups" && <BackupsSection client={client} project={project} backups={backups} loading={loading} error={null} onChanged={() => void load()} />}
          {tab === "migrations" && <MigrationSection client={client} project={project} migrations={migrations} loading={loading} error={null} onChanged={() => void load()} />}
        </>
      ) : null}

      <ConfirmDialog
        open={pendingDelete !== null}
        title={pendingDelete?.kind === "table" ? "Eliminar tabla" : pendingDelete?.kind === "index" ? "Eliminar índice" : "Eliminar trigger"}
        confirmLabel="Eliminar"
        busy={busy}
        onConfirm={() => void confirmDelete()}
        onClose={() => setPendingDelete(null)}
      >
        {pendingDelete?.kind === "table" ? (
          <p>Se eliminará la tabla <code>{pendingDelete.name}</code> y sus datos. Esta acción no se puede deshacer.</p>
        ) : pendingDelete?.kind === "index" ? (
          <p>Se eliminará el índice <code>{pendingDelete.name}</code> de <code>{pendingDelete.table}</code>.</p>
        ) : pendingDelete ? (
          <p>Se eliminará el trigger <code>{pendingDelete.name}</code> de <code>{pendingDelete.table}</code>.</p>
        ) : null}
      </ConfirmDialog>
    </section>
  );
}
