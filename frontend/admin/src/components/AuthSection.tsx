import { useCallback, useEffect, useState, type FormEvent } from "react";
import type {
  AuthAuditPage,
  AuthPermissionItem,
  AuthRoleItem,
  AuthSessionPage,
  AuthSettings,
  AuthUserListItem,
  AuthUserPage,
  AuthUserStatus,
  ControlClient,
  Project
} from "../lib/control-client";
import { errorText, formatDate, shortId } from "../lib/format";
import { ConfirmDialog } from "./ConfirmDialog";
import { Notice } from "./Notice";

interface AuthSectionProps {
  readonly client: ControlClient;
  readonly project: Project | null;
}

type AuthTab = "users" | "sessions" | "roles" | "permissions" | "settings" | "audit";

const tabs: readonly { readonly id: AuthTab; readonly label: string }[] = [
  { id: "users", label: "Usuarios" },
  { id: "sessions", label: "Sesiones" },
  { id: "roles", label: "Roles" },
  { id: "permissions", label: "Permisos" },
  { id: "settings", label: "Configuración" },
  { id: "audit", label: "Auditoría" }
];

interface SettingsDraft {
  allowSignups: boolean;
  requireEmailConfirmation: boolean;
  passwordMinLength: string;
  accessTokenLifetimeMinutes: string;
  refreshTokenLifetimeDays: string;
  siteUrl: string;
  redirectUrls: string;
}

const emptySettings: SettingsDraft = {
  allowSignups: true,
  requireEmailConfirmation: false,
  passwordMinLength: "8",
  accessTokenLifetimeMinutes: "15",
  refreshTokenLifetimeDays: "7",
  siteUrl: "",
  redirectUrls: ""
};

function statusLabel(user: AuthUserListItem): string {
  if (user.disabledAt !== null) return "Deshabilitado";
  if (user.bannedUntil !== null && new Date(user.bannedUntil).getTime() > Date.now()) return "Bloqueado";
  return "Activo";
}

export function AuthSection({ client, project }: AuthSectionProps) {
  const projectId = project?.id ?? null;

  const [tab, setTab] = useState<AuthTab>("users");
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  // Users
  const [users, setUsers] = useState<AuthUserPage | null>(null);
  const [usersLoading, setUsersLoading] = useState(false);
  const [searchDraft, setSearchDraft] = useState("");
  const [statusDraft, setStatusDraft] = useState<AuthUserStatus | "">("");
  const [userQuery, setUserQuery] = useState<{
    readonly search: string;
    readonly status: AuthUserStatus | "";
    readonly page: number;
  }>({ search: "", status: "", page: 1 });

  const [showCreateUser, setShowCreateUser] = useState(false);
  const [newUser, setNewUser] = useState({
    email: "",
    password: "",
    displayName: "",
    phone: "",
    emailConfirmed: true,
    roleIds: [] as string[]
  });

  const [editingUser, setEditingUser] = useState<AuthUserListItem | null>(null);
  const [editUser, setEditUser] = useState({
    displayName: "",
    phone: "",
    emailConfirmed: false,
    disabled: false,
    password: "",
    roleIds: [] as string[]
  });

  // Sessions
  const [sessions, setSessions] = useState<AuthSessionPage | null>(null);
  const [sessionsLoading, setSessionsLoading] = useState(false);
  const [sessionsPage, setSessionsPage] = useState(1);

  // Roles and permissions
  const [roles, setRoles] = useState<AuthRoleItem[]>([]);
  const [permissions, setPermissions] = useState<AuthPermissionItem[]>([]);
  const [showCreateRole, setShowCreateRole] = useState(false);
  const [newRole, setNewRole] = useState({ name: "", description: "" });
  const [editingRole, setEditingRole] = useState<AuthRoleItem | null>(null);
  const [editRole, setEditRole] = useState({ name: "", description: "" });
  const [rolePermissionsTarget, setRolePermissionsTarget] = useState<AuthRoleItem | null>(null);
  const [rolePermissionIds, setRolePermissionIds] = useState<readonly string[]>([]);
  const [showCreatePermission, setShowCreatePermission] = useState(false);
  const [newPermission, setNewPermission] = useState({
    name: "",
    resource: "",
    action: "",
    description: ""
  });

  // Settings
  const [settings, setSettings] = useState<AuthSettings | null>(null);
  const [settingsDraft, setSettingsDraft] = useState<SettingsDraft>(emptySettings);

  // Audit
  const [audit, setAudit] = useState<AuthAuditPage | null>(null);
  const [auditActionDraft, setAuditActionDraft] = useState("");
  const [auditQuery, setAuditQuery] = useState({ action: "", page: 1 });

  // Deletion confirmation
  const [userToDelete, setUserToDelete] = useState<AuthUserListItem | null>(null);
  const [roleToDelete, setRoleToDelete] = useState<AuthRoleItem | null>(null);
  const [permissionToDelete, setPermissionToDelete] = useState<AuthPermissionItem | null>(null);

  const loadUsers = useCallback(async () => {
    if (!projectId) return;
    setUsersLoading(true);
    try {
      const result = await client.listAuthUsers(projectId, {
        search: userQuery.search,
        status: userQuery.status,
        page: userQuery.page,
        pageSize: 25
      });
      setUsers(result);
      setError(null);
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setUsersLoading(false);
    }
  }, [client, projectId, userQuery]);

  const loadRolesAndPermissions = useCallback(async () => {
    if (!projectId) return;
    try {
      const [roleList, permissionList] = await Promise.all([
        client.listAuthRoles(projectId),
        client.listAuthPermissions(projectId)
      ]);
      setRoles(roleList);
      setPermissions(permissionList);
    } catch (cause) {
      setError(errorText(cause));
    }
  }, [client, projectId]);

  const loadSessions = useCallback(async () => {
    if (!projectId) return;
    setSessionsLoading(true);
    try {
      const result = await client.listAuthSessions(projectId, { page: sessionsPage, pageSize: 25 });
      setSessions(result);
      setError(null);
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setSessionsLoading(false);
    }
  }, [client, projectId, sessionsPage]);

  const loadAudit = useCallback(async () => {
    if (!projectId) return;
    try {
      const result = await client.listAuthAudit(projectId, {
        action: auditQuery.action,
        page: auditQuery.page,
        pageSize: 25
      });
      setAudit(result);
      setError(null);
    } catch (cause) {
      setError(errorText(cause));
    }
  }, [client, auditQuery, projectId]);

  useEffect(() => {
    setUsers(null);
    setSessions(null);
    setSettings(null);
    setAudit(null);
    setEditingUser(null);
    setRolePermissionsTarget(null);
    void loadRolesAndPermissions();
  }, [projectId, loadRolesAndPermissions]);

  useEffect(() => {
    if (tab === "users") void loadUsers();
  }, [tab, loadUsers]);

  useEffect(() => {
    if (tab === "sessions") void loadSessions();
  }, [tab, loadSessions]);

  useEffect(() => {
    if (tab === "audit") void loadAudit();
  }, [tab, loadAudit]);

  useEffect(() => {
    if (tab !== "settings" || !projectId || settings !== null) return;
    let active = true;
    client
      .getAuthSettings(projectId)
      .then((result) => {
        if (!active) return;
        setSettings(result);
        setSettingsDraft({
          allowSignups: result.allowSignups,
          requireEmailConfirmation: result.requireEmailConfirmation,
          passwordMinLength: String(result.passwordMinLength),
          accessTokenLifetimeMinutes: String(result.accessTokenLifetimeMinutes),
          refreshTokenLifetimeDays: String(result.refreshTokenLifetimeDays),
          siteUrl: result.siteUrl ?? "",
          redirectUrls: result.redirectUrls.join("\n")
        });
      })
      .catch((cause: unknown) => {
        if (active) setError(errorText(cause));
      });
    return () => {
      active = false;
    };
  }, [tab, projectId, settings, client]);

  if (!project) {
    return (
      <section className="leaf__content">
        <h2 className="leaf__title">Autenticación</h2>
        <p className="leaf__subtitle">Selecciona un proyecto para administrar sus usuarios.</p>
      </section>
    );
  }

  function toggleNewUserRole(roleId: string): void {
    setNewUser((current) => ({
      ...current,
      roleIds: current.roleIds.includes(roleId)
        ? current.roleIds.filter((id) => id !== roleId)
        : [...current.roleIds, roleId]
    }));
  }

  function toggleEditUserRole(roleId: string): void {
    setEditUser((current) => ({
      ...current,
      roleIds: current.roleIds.includes(roleId)
        ? current.roleIds.filter((id) => id !== roleId)
        : [...current.roleIds, roleId]
    }));
  }

  async function handleCreateUser(event: FormEvent<HTMLFormElement>): Promise<void> {
    event.preventDefault();
    if (!projectId) return;
    if (newUser.email.trim() === "" || newUser.password.length < 8) {
      setError("Email obligatorio y contraseña de al menos 8 caracteres.");
      return;
    }

    setBusy(true);
    setError(null);
    try {
      await client.createAuthUser(projectId, {
        email: newUser.email.trim(),
        password: newUser.password,
        ...(newUser.displayName.trim() ? { displayName: newUser.displayName.trim() } : {}),
        ...(newUser.phone.trim() ? { phone: newUser.phone.trim() } : {}),
        emailConfirmed: newUser.emailConfirmed,
        ...(newUser.roleIds.length > 0 ? { roleIds: newUser.roleIds } : {})
      });
      setNotice(`Usuario ${newUser.email.trim()} creado.`);
      setNewUser({
        email: "",
        password: "",
        displayName: "",
        phone: "",
        emailConfirmed: true,
        roleIds: []
      });
      setShowCreateUser(false);
      await loadUsers();
      await loadRolesAndPermissions();
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setBusy(false);
    }
  }

  function beginEditUser(user: AuthUserListItem): void {
    setEditingUser(user);
    setEditUser({
      displayName: user.displayName ?? "",
      phone: user.phone ?? "",
      emailConfirmed: user.emailVerifiedAt !== null,
      disabled: user.disabledAt !== null,
      password: "",
      roleIds: [...user.roleIds]
    });
    setNotice(null);
  }

  async function handleSaveUser(): Promise<void> {
    if (!projectId || !editingUser) return;
    setBusy(true);
    setError(null);
    try {
      await client.updateAuthUser(projectId, editingUser.id, {
        displayName: editUser.displayName.trim(),
        phone: editUser.phone.trim(),
        emailConfirmed: editUser.emailConfirmed,
        disabled: editUser.disabled
      });
      await client.setAuthUserRoles(projectId, editingUser.id, editUser.roleIds);
      if (editUser.password.trim() !== "") {
        await client.setAuthUserPassword(projectId, editingUser.id, editUser.password);
      }
      setNotice(`Usuario ${editingUser.email} actualizado.`);
      setEditingUser(null);
      await loadUsers();
      await loadRolesAndPermissions();
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setBusy(false);
    }
  }

  async function handleRevokeUserSessions(user: AuthUserListItem): Promise<void> {
    if (!projectId) return;
    setBusy(true);
    setError(null);
    try {
      const revoked = await client.revokeAuthUserSessions(projectId, user.id);
      setNotice(`Se revocaron ${revoked} sesiones de ${user.email}.`);
      await loadSessions();
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setBusy(false);
    }
  }

  async function handleDeleteUser(): Promise<void> {
    if (!projectId || !userToDelete) return;
    setBusy(true);
    setError(null);
    try {
      await client.deleteAuthUser(projectId, userToDelete.id);
      setNotice(`Usuario ${userToDelete.email} eliminado.`);
      if (editingUser?.id === userToDelete.id) {
        setEditingUser(null);
      }
      setUserToDelete(null);
      await loadUsers();
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setBusy(false);
    }
  }

  async function handleCreateRole(event: FormEvent<HTMLFormElement>): Promise<void> {
    event.preventDefault();
    if (!projectId || newRole.name.trim() === "") {
      setError("El nombre del rol es obligatorio.");
      return;
    }
    setBusy(true);
    setError(null);
    try {
      await client.createAuthRole(projectId, {
        name: newRole.name.trim(),
        ...(newRole.description.trim() ? { description: newRole.description.trim() } : {})
      });
      setNotice(`Rol ${newRole.name.trim()} creado.`);
      setNewRole({ name: "", description: "" });
      setShowCreateRole(false);
      await loadRolesAndPermissions();
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setBusy(false);
    }
  }

  function beginEditRole(role: AuthRoleItem): void {
    setEditingRole(role);
    setEditRole({ name: role.name, description: role.description ?? "" });
  }

  async function handleSaveRole(): Promise<void> {
    if (!projectId || !editingRole) return;
    setBusy(true);
    setError(null);
    try {
      await client.updateAuthRole(projectId, editingRole.id, {
        name: editRole.name.trim(),
        ...(editRole.description.trim() ? { description: editRole.description.trim() } : {})
      });
      setNotice(`Rol ${editRole.name.trim()} actualizado.`);
      setEditingRole(null);
      await loadRolesAndPermissions();
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setBusy(false);
    }
  }

  async function handleDeleteRole(): Promise<void> {
    if (!projectId || !roleToDelete) return;
    setBusy(true);
    setError(null);
    try {
      await client.deleteAuthRole(projectId, roleToDelete.id);
      setNotice(`Rol ${roleToDelete.name} eliminado.`);
      if (rolePermissionsTarget?.id === roleToDelete.id) {
        setRolePermissionsTarget(null);
      }
      setRoleToDelete(null);
      await loadRolesAndPermissions();
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setBusy(false);
    }
  }

  async function openRolePermissions(role: AuthRoleItem): Promise<void> {
    if (!projectId) return;
    setError(null);
    try {
      const ids = await client.listAuthRolePermissions(projectId, role.id);
      setRolePermissionsTarget(role);
      setRolePermissionIds(ids);
    } catch (cause) {
      setError(errorText(cause));
    }
  }

  async function handleSaveRolePermissions(): Promise<void> {
    if (!projectId || !rolePermissionsTarget) return;
    setBusy(true);
    setError(null);
    try {
      await client.setAuthRolePermissions(projectId, rolePermissionsTarget.id, rolePermissionIds);
      setNotice(`Permisos de ${rolePermissionsTarget.name} actualizados.`);
      setRolePermissionsTarget(null);
      await loadRolesAndPermissions();
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setBusy(false);
    }
  }

  async function handleCreatePermission(event: FormEvent<HTMLFormElement>): Promise<void> {
    event.preventDefault();
    if (!projectId) return;
    if (
      newPermission.name.trim() === "" ||
      newPermission.resource.trim() === "" ||
      newPermission.action.trim() === ""
    ) {
      setError("Nombre, recurso y acción son obligatorios.");
      return;
    }
    setBusy(true);
    setError(null);
    try {
      await client.createAuthPermission(projectId, {
        name: newPermission.name.trim(),
        resource: newPermission.resource.trim(),
        action: newPermission.action.trim(),
        ...(newPermission.description.trim()
          ? { description: newPermission.description.trim() }
          : {})
      });
      setNotice(`Permiso ${newPermission.name.trim()} creado.`);
      setNewPermission({ name: "", resource: "", action: "", description: "" });
      setShowCreatePermission(false);
      await loadRolesAndPermissions();
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setBusy(false);
    }
  }

  async function handleDeletePermission(): Promise<void> {
    if (!projectId || !permissionToDelete) return;
    setBusy(true);
    setError(null);
    try {
      await client.deleteAuthPermission(projectId, permissionToDelete.id);
      setNotice(`Permiso ${permissionToDelete.name} eliminado.`);
      setPermissionToDelete(null);
      await loadRolesAndPermissions();
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setBusy(false);
    }
  }

  async function handleSaveSettings(event: FormEvent<HTMLFormElement>): Promise<void> {
    event.preventDefault();
    if (!projectId) return;
    setBusy(true);
    setError(null);
    try {
      const updated = await client.updateAuthSettings(projectId, {
        allowSignups: settingsDraft.allowSignups,
        requireEmailConfirmation: settingsDraft.requireEmailConfirmation,
        passwordMinLength: Number(settingsDraft.passwordMinLength),
        accessTokenLifetimeMinutes: Number(settingsDraft.accessTokenLifetimeMinutes),
        refreshTokenLifetimeDays: Number(settingsDraft.refreshTokenLifetimeDays),
        siteUrl: settingsDraft.siteUrl.trim(),
        redirectUrls: settingsDraft.redirectUrls
          .split("\n")
          .map((line) => line.trim())
          .filter((line) => line.length > 0)
      });
      setSettings(updated);
      setNotice("Configuración de autenticación guardada.");
    } catch (cause) {
      setError(errorText(cause));
    } finally {
      setBusy(false);
    }
  }

  function applyUserSearch(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    setUserQuery({ search: searchDraft.trim(), status: statusDraft, page: 1 });
  }

  function applyAuditSearch(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    setAuditQuery({ action: auditActionDraft.trim(), page: 1 });
  }

  const roleCheckboxes = (selected: readonly string[], onToggle: (id: string) => void) =>
    roles.length === 0 ? (
      <p className="empty-inline">No hay roles definidos.</p>
    ) : (
      <div className="checkbox-grid">
        {roles.map((role) => (
          <label key={role.id} className="check-row">
            <input
              type="checkbox"
              checked={selected.includes(role.id)}
              onChange={() => onToggle(role.id)}
            />
            {role.name}
          </label>
        ))}
      </div>
    );

  return (
    <section className="leaf__content" aria-labelledby="auth-heading">
      <div className="leaf__toolbar">
        <div>
          <h2 id="auth-heading" className="leaf__title">
            Autenticación
          </h2>
          <p className="leaf__subtitle">
            Usuarios finales de <span className="mono">{project.slug}</span>. Esquema privado{" "}
            <span className="mono">auth</span>, nunca expuesto en <span className="mono">/rest/v1</span>.
          </p>
        </div>
        {tab === "users" ? (
          <button
            type="button"
            className="button button--primary"
            onClick={() => setShowCreateUser((open) => !open)}
          >
            {showCreateUser ? "Cerrar formulario" : "Añadir usuario"}
          </button>
        ) : null}
      </div>

      <nav className="subtabs" aria-label="Secciones de autenticación">
        {tabs.map((item) => (
          <button
            key={item.id}
            type="button"
            className={`subtabs__button${tab === item.id ? " subtabs__button--active" : ""}`}
            aria-current={tab === item.id ? "page" : undefined}
            onClick={() => {
              setTab(item.id);
              setError(null);
            }}
          >
            {item.label}
          </button>
        ))}
      </nav>

      {error ? <Notice tone="error" title="No se pudo completar la operación">{error}</Notice> : null}
      {notice ? <Notice title="Hecho">{notice}</Notice> : null}

      {tab === "users" ? (
        <>
          {showCreateUser ? (
            <form className="form" onSubmit={(event) => void handleCreateUser(event)} noValidate>
              <div className="field field--grow">
                <label htmlFor="auth-new-email">Email</label>
                <input
                  id="auth-new-email"
                  type="email"
                  autoComplete="off"
                  value={newUser.email}
                  onChange={(event) => setNewUser({ ...newUser, email: event.target.value })}
                  required
                />
              </div>
              <div className="field">
                <label htmlFor="auth-new-password">Contraseña inicial</label>
                <input
                  id="auth-new-password"
                  type="password"
                  autoComplete="new-password"
                  value={newUser.password}
                  onChange={(event) => setNewUser({ ...newUser, password: event.target.value })}
                  minLength={8}
                  required
                />
              </div>
              <div className="field">
                <label htmlFor="auth-new-display">Nombre visible</label>
                <input
                  id="auth-new-display"
                  value={newUser.displayName}
                  onChange={(event) => setNewUser({ ...newUser, displayName: event.target.value })}
                />
              </div>
              <div className="field">
                <label htmlFor="auth-new-phone">Teléfono</label>
                <input
                  id="auth-new-phone"
                  value={newUser.phone}
                  onChange={(event) => setNewUser({ ...newUser, phone: event.target.value })}
                />
              </div>
              <label className="check-row field--check">
                <input
                  type="checkbox"
                  checked={newUser.emailConfirmed}
                  onChange={(event) =>
                    setNewUser({ ...newUser, emailConfirmed: event.target.checked })
                  }
                />
                Email confirmado
              </label>
              <fieldset className="filter-set">
                <legend>Roles</legend>
                {roleCheckboxes(newUser.roleIds, toggleNewUserRole)}
              </fieldset>
              <button type="submit" className="button button--primary" disabled={busy}>
                {busy ? "Creando…" : "Crear usuario"}
              </button>
            </form>
          ) : null}

          {editingUser ? (
            <div className="leaf__group auth-detail">
              <div className="leaf__toolbar">
                <div>
                  <h3 className="leaf__group-title">Editar usuario</h3>
                  <p className="leaf__subtitle mono">{editingUser.email}</p>
                </div>
                <button
                  type="button"
                  className="button button--ghost button--small"
                  onClick={() => setEditingUser(null)}
                >
                  Cerrar
                </button>
              </div>
              <div className="form auth-detail__form">
                <div className="field">
                  <label htmlFor="auth-edit-display">Nombre visible</label>
                  <input
                    id="auth-edit-display"
                    value={editUser.displayName}
                    onChange={(event) => setEditUser({ ...editUser, displayName: event.target.value })}
                  />
                </div>
                <div className="field">
                  <label htmlFor="auth-edit-phone">Teléfono</label>
                  <input
                    id="auth-edit-phone"
                    value={editUser.phone}
                    onChange={(event) => setEditUser({ ...editUser, phone: event.target.value })}
                  />
                </div>
                <div className="field">
                  <label htmlFor="auth-edit-password">Nueva contraseña</label>
                  <input
                    id="auth-edit-password"
                    type="password"
                    autoComplete="new-password"
                    placeholder="Sin cambios"
                    value={editUser.password}
                    onChange={(event) => setEditUser({ ...editUser, password: event.target.value })}
                  />
                </div>
                <label className="check-row field--check">
                  <input
                    type="checkbox"
                    checked={editUser.emailConfirmed}
                    onChange={(event) =>
                      setEditUser({ ...editUser, emailConfirmed: event.target.checked })
                    }
                  />
                  Email confirmado
                </label>
                <label className="check-row field--check">
                  <input
                    type="checkbox"
                    checked={editUser.disabled}
                    onChange={(event) =>
                      setEditUser({ ...editUser, disabled: event.target.checked })
                    }
                  />
                  Deshabilitado
                </label>
                <fieldset className="filter-set">
                  <legend>Roles</legend>
                  {roleCheckboxes(editUser.roleIds, toggleEditUserRole)}
                </fieldset>
                <div className="field__row">
                  <button
                    type="button"
                    className="button button--primary"
                    disabled={busy}
                    onClick={() => void handleSaveUser()}
                  >
                    {busy ? "Guardando…" : "Guardar cambios"}
                  </button>
                  <button
                    type="button"
                    className="button button--ghost"
                    disabled={busy}
                    onClick={() => void handleRevokeUserSessions(editingUser)}
                  >
                    Revocar sesiones
                  </button>
                  <button
                    type="button"
                    className="button button--danger"
                    disabled={busy}
                    onClick={() => setUserToDelete(editingUser)}
                  >
                    Eliminar usuario
                  </button>
                </div>
              </div>
            </div>
          ) : null}

          <div className="leaf__group">
            <div>
              <form className="form form--inline" onSubmit={applyUserSearch}>
                <div className="field field--grow">
                  <label htmlFor="auth-user-search">Buscar por email o nombre</label>
                  <input
                    id="auth-user-search"
                    value={searchDraft}
                    onChange={(event) => setSearchDraft(event.target.value)}
                    placeholder="ana@ejemplo.com"
                  />
                </div>
                <div className="field">
                  <label htmlFor="auth-user-status">Estado</label>
                  <select
                    id="auth-user-status"
                    value={statusDraft}
                    onChange={(event) =>
                      setStatusDraft(event.target.value as AuthUserStatus | "")
                    }
                  >
                    <option value="">Todos</option>
                    <option value="active">Activos</option>
                    <option value="disabled">Deshabilitados</option>
                    <option value="banned">Bloqueados</option>
                  </select>
                </div>
                <button type="submit" className="button button--small">Buscar</button>
              </form>
            </div>

            {usersLoading ? (
              <p className="loading" role="status">Cargando usuarios…</p>
            ) : users && users.items.length === 0 ? (
              <div className="empty">
                <p className="empty__title">No hay usuarios en este proyecto</p>
                <p>Las cuentas creadas aquí pertenecen solo a este proyecto.</p>
              </div>
            ) : users ? (
              <>
                <div className="table-wrap">
                  <table className="data-table data-table--dense">
                    <caption className="sr-only">Usuarios del proyecto</caption>
                    <thead>
                      <tr>
                        <th scope="col">UID</th>
                        <th scope="col">Nombre visible</th>
                        <th scope="col">Email</th>
                        <th scope="col">Teléfono</th>
                        <th scope="col">Proveedores</th>
                        <th scope="col">Roles</th>
                        <th scope="col">Último acceso</th>
                        <th scope="col">Creado</th>
                        <th scope="col">Estado</th>
                        <th scope="col">Acciones</th>
                      </tr>
                    </thead>
                    <tbody>
                      {users.items.map((user) => (
                        <tr key={user.id} className={editingUser?.id === user.id ? "row--selected" : undefined}>
                          <td data-label="UID" className="mono cell-id">{shortId(user.id)}</td>
                          <td data-label="Nombre visible">{user.displayName ?? "—"}</td>
                          <td data-label="Email">{user.email}</td>
                          <td data-label="Teléfono">{user.phone ?? "—"}</td>
                          <td data-label="Proveedores">{user.providers.join(", ") || "—"}</td>
                          <td data-label="Roles">{user.roleNames.join(", ") || "—"}</td>
                          <td data-label="Último acceso" className="mono">
                            {user.lastSignInAt ? formatDate(user.lastSignInAt) : "—"}
                          </td>
                          <td data-label="Creado" className="mono">{formatDate(user.createdAt)}</td>
                          <td data-label="Estado">{statusLabel(user)}</td>
                          <td data-label="Acciones">
                            <div className="row-actions">
                              <button
                                type="button"
                                className="button button--small button--ghost"
                                onClick={() => beginEditUser(user)}
                              >
                                Editar
                              </button>
                            </div>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
                <div className="pagination">
                  <span className="muted">
                    {users.total === 0
                      ? "0 usuarios"
                      : `${(users.page - 1) * users.pageSize + 1}–${Math.min(
                          users.page * users.pageSize,
                          users.total
                        )} de ${users.total}`}
                  </span>
                  <div className="row-actions">
                    <button
                      type="button"
                      className="button button--small button--ghost"
                      disabled={users.page <= 1}
                      onClick={() => setUserQuery((current) => ({ ...current, page: current.page - 1 }))}
                    >
                      Anterior
                    </button>
                    <button
                      type="button"
                      className="button button--small button--ghost"
                      disabled={users.page * users.pageSize >= users.total}
                      onClick={() => setUserQuery((current) => ({ ...current, page: current.page + 1 }))}
                    >
                      Siguiente
                    </button>
                  </div>
                </div>
              </>
            ) : null}
          </div>
        </>
      ) : null}

      {tab === "sessions" ? (
        <div className="leaf__group">
          {sessionsLoading ? (
            <p className="loading" role="status">Cargando sesiones…</p>
          ) : sessions && sessions.items.length === 0 ? (
            <div className="empty">
              <p className="empty__title">No hay sesiones registradas</p>
              <p>Las sesiones aparecen cuando un usuario inicia sesión con la API pública.</p>
            </div>
          ) : sessions ? (
            <>
              <div className="table-wrap">
                <table className="data-table data-table--dense">
                  <caption className="sr-only">Sesiones de usuarios</caption>
                  <thead>
                    <tr>
                      <th scope="col">Usuario</th>
                      <th scope="col">Creada</th>
                      <th scope="col">Último uso</th>
                      <th scope="col">Expira</th>
                      <th scope="col">IP</th>
                      <th scope="col">Cliente</th>
                      <th scope="col">Estado</th>
                      <th scope="col">Acciones</th>
                    </tr>
                  </thead>
                  <tbody>
                    {sessions.items.map((session) => (
                      <tr key={session.id} className={session.revokedAt ? "row--revoked" : undefined}>
                        <td data-label="Usuario">{session.userEmail}</td>
                        <td data-label="Creada" className="mono">{formatDate(session.createdAt)}</td>
                        <td data-label="Último uso" className="mono">
                          {session.lastUsedAt ? formatDate(session.lastUsedAt) : "—"}
                        </td>
                        <td data-label="Expira" className="mono">{formatDate(session.expiresAt)}</td>
                        <td data-label="IP" className="mono">{session.ip ?? "—"}</td>
                        <td data-label="Cliente">{session.userAgent ?? "—"}</td>
                        <td data-label="Estado">
                          {session.revokedAt ? "Revocada" : session.consumedAt ? "Consumida" : "Activa"}
                        </td>
                        <td data-label="Acciones">
                          <button
                            type="button"
                            className="button button--small button--danger"
                            disabled={busy || session.revokedAt !== null}
                            onClick={() => {
                              if (!projectId) return;
                              setBusy(true);
                              client
                                .revokeAuthSession(projectId, session.id)
                                .then(() => {
                                  setNotice("Sesión revocada.");
                                  return loadSessions();
                                })
                                .catch((cause: unknown) => setError(errorText(cause)))
                                .finally(() => setBusy(false));
                            }}
                          >
                            Revocar
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <div className="pagination">
                <span className="muted">
                  {sessions.total === 0
                    ? "0 sesiones"
                    : `${(sessions.page - 1) * sessions.pageSize + 1}–${Math.min(
                        sessions.page * sessions.pageSize,
                        sessions.total
                      )} de ${sessions.total}`}
                </span>
                <div className="row-actions">
                  <button
                    type="button"
                    className="button button--small button--ghost"
                    disabled={sessions.page <= 1}
                    onClick={() => setSessionsPage((page) => Math.max(1, page - 1))}
                  >
                    Anterior
                  </button>
                  <button
                    type="button"
                    className="button button--small button--ghost"
                    disabled={sessions.page * sessions.pageSize >= sessions.total}
                    onClick={() => setSessionsPage((page) => page + 1)}
                  >
                    Siguiente
                  </button>
                </div>
              </div>
            </>
          ) : null}
        </div>
      ) : null}

      {tab === "roles" ? (
        <>
          <div className="leaf__toolbar">
            <div>
              <h3 className="leaf__group-title">Roles</h3>
              <p className="leaf__subtitle">Agrupa permisos y asígnalos a los usuarios del proyecto.</p>
            </div>
            <button
              type="button"
              className="button button--small button--primary"
              onClick={() => setShowCreateRole((open) => !open)}
            >
              {showCreateRole ? "Cerrar" : "Nuevo rol"}
            </button>
          </div>

          {showCreateRole ? (
            <form className="form" onSubmit={(event) => void handleCreateRole(event)}>
              <div className="field">
                <label htmlFor="auth-role-name">Nombre</label>
                <input
                  id="auth-role-name"
                  value={newRole.name}
                  onChange={(event) => setNewRole({ ...newRole, name: event.target.value })}
                />
              </div>
              <div className="field field--grow">
                <label htmlFor="auth-role-description">Descripción</label>
                <input
                  id="auth-role-description"
                  value={newRole.description}
                  onChange={(event) => setNewRole({ ...newRole, description: event.target.value })}
                />
              </div>
              <button type="submit" className="button button--primary" disabled={busy}>
                Crear rol
              </button>
            </form>
          ) : null}

          {editingRole ? (
            <div className="form">
              <div className="field">
                <label htmlFor="auth-role-edit-name">Nombre</label>
                <input
                  id="auth-role-edit-name"
                  value={editRole.name}
                  onChange={(event) => setEditRole({ ...editRole, name: event.target.value })}
                />
              </div>
              <div className="field field--grow">
                <label htmlFor="auth-role-edit-description">Descripción</label>
                <input
                  id="auth-role-edit-description"
                  value={editRole.description}
                  onChange={(event) => setEditRole({ ...editRole, description: event.target.value })}
                />
              </div>
              <button type="button" className="button button--primary" disabled={busy} onClick={() => void handleSaveRole()}>
                Guardar
              </button>
              <button type="button" className="button button--ghost" onClick={() => setEditingRole(null)}>
                Cancelar
              </button>
            </div>
          ) : null}

          {rolePermissionsTarget ? (
            <div className="leaf__group auth-detail">
              <div className="leaf__toolbar">
                <div>
                  <h3 className="leaf__group-title">Permisos de {rolePermissionsTarget.name}</h3>
                  <p className="leaf__subtitle">Marca los permisos que concede este rol.</p>
                </div>
                <button
                  type="button"
                  className="button button--ghost button--small"
                  onClick={() => setRolePermissionsTarget(null)}
                >
                  Cerrar
                </button>
              </div>
              <div className="form auth-detail__form">
                {permissions.length === 0 ? (
                  <p className="empty-inline">No hay permisos definidos.</p>
                ) : (
                  <div className="checkbox-grid">
                    {permissions.map((permission) => (
                      <label key={permission.id} className="check-row">
                        <input
                          type="checkbox"
                          checked={rolePermissionIds.includes(permission.id)}
                          onChange={() =>
                            setRolePermissionIds((current) =>
                              current.includes(permission.id)
                                ? current.filter((id) => id !== permission.id)
                                : [...current, permission.id]
                            )
                          }
                        />
                        <span>
                          <span className="mono">{permission.name}</span>
                          <span className="cell-sub muted">
                            {permission.resource}:{permission.action}
                          </span>
                        </span>
                      </label>
                    ))}
                  </div>
                )}
                <div className="field__row">
                  <button
                    type="button"
                    className="button button--primary"
                    disabled={busy}
                    onClick={() => void handleSaveRolePermissions()}
                  >
                    Guardar permisos
                  </button>
                </div>
              </div>
            </div>
          ) : null}

          {roles.length === 0 ? (
            <div className="empty">
              <p className="empty__title">No hay roles en este proyecto</p>
              <p>Crea un rol para agrupar permisos.</p>
            </div>
          ) : (
            <div className="table-wrap">
              <table className="data-table data-table--dense">
                <caption className="sr-only">Roles del proyecto</caption>
                <thead>
                  <tr>
                    <th scope="col">Nombre</th>
                    <th scope="col">Descripción</th>
                    <th scope="col">Usuarios</th>
                    <th scope="col">Permisos</th>
                    <th scope="col">Creado</th>
                    <th scope="col">Acciones</th>
                  </tr>
                </thead>
                <tbody>
                  {roles.map((role) => (
                    <tr key={role.id}>
                      <td data-label="Nombre" className="strong">{role.name}</td>
                      <td data-label="Descripción">{role.description ?? "—"}</td>
                      <td data-label="Usuarios">{role.userCount}</td>
                      <td data-label="Permisos">{role.permissionCount}</td>
                      <td data-label="Creado" className="mono">{formatDate(role.createdAt)}</td>
                      <td data-label="Acciones">
                        <div className="row-actions">
                          <button type="button" className="button button--small button--ghost" onClick={() => void openRolePermissions(role)}>
                            Permisos
                          </button>
                          <button type="button" className="button button--small button--ghost" onClick={() => beginEditRole(role)}>
                            Editar
                          </button>
                          <button type="button" className="button button--small button--danger" onClick={() => setRoleToDelete(role)}>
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
        </>
      ) : null}

      {tab === "permissions" ? (
        <>
          <div className="leaf__toolbar">
            <div>
              <h3 className="leaf__group-title">Permisos</h3>
              <p className="leaf__subtitle">Recurso y acción que un rol puede conceder.</p>
            </div>
            <button
              type="button"
              className="button button--small button--primary"
              onClick={() => setShowCreatePermission((open) => !open)}
            >
              {showCreatePermission ? "Cerrar" : "Nuevo permiso"}
            </button>
          </div>

          {showCreatePermission ? (
            <form className="form" onSubmit={(event) => void handleCreatePermission(event)}>
              <div className="field">
                <label htmlFor="auth-permission-name">Nombre</label>
                <input
                  id="auth-permission-name"
                  value={newPermission.name}
                  onChange={(event) => setNewPermission({ ...newPermission, name: event.target.value })}
                />
              </div>
              <div className="field">
                <label htmlFor="auth-permission-resource">Recurso</label>
                <input
                  id="auth-permission-resource"
                  value={newPermission.resource}
                  onChange={(event) => setNewPermission({ ...newPermission, resource: event.target.value })}
                />
              </div>
              <div className="field">
                <label htmlFor="auth-permission-action">Acción</label>
                <input
                  id="auth-permission-action"
                  value={newPermission.action}
                  onChange={(event) => setNewPermission({ ...newPermission, action: event.target.value })}
                />
              </div>
              <div className="field field--grow">
                <label htmlFor="auth-permission-description">Descripción</label>
                <input
                  id="auth-permission-description"
                  value={newPermission.description}
                  onChange={(event) =>
                    setNewPermission({ ...newPermission, description: event.target.value })
                  }
                />
              </div>
              <button type="submit" className="button button--primary" disabled={busy}>
                Crear permiso
              </button>
            </form>
          ) : null}

          {permissions.length === 0 ? (
            <div className="empty">
              <p className="empty__title">No hay permisos en este proyecto</p>
              <p>Define permisos y asígnalos a un rol.</p>
            </div>
          ) : (
            <div className="table-wrap">
              <table className="data-table data-table--dense">
                <caption className="sr-only">Permisos del proyecto</caption>
                <thead>
                  <tr>
                    <th scope="col">Nombre</th>
                    <th scope="col">Recurso</th>
                    <th scope="col">Acción</th>
                    <th scope="col">Descripción</th>
                    <th scope="col">Creado</th>
                    <th scope="col">Acciones</th>
                  </tr>
                </thead>
                <tbody>
                  {permissions.map((permission) => (
                    <tr key={permission.id}>
                      <td data-label="Nombre" className="mono">{permission.name}</td>
                      <td data-label="Recurso">{permission.resource}</td>
                      <td data-label="Acción">{permission.action}</td>
                      <td data-label="Descripción">{permission.description ?? "—"}</td>
                      <td data-label="Creado" className="mono">{formatDate(permission.createdAt)}</td>
                      <td data-label="Acciones">
                        <button
                          type="button"
                          className="button button--small button--danger"
                          onClick={() => setPermissionToDelete(permission)}
                        >
                          Eliminar
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </>
      ) : null}

      {tab === "settings" ? (
        settings ? (
          <form className="form auth-settings" onSubmit={(event) => void handleSaveSettings(event)}>
            <label className="check-row field--check">
              <input
                type="checkbox"
                checked={settingsDraft.allowSignups}
                onChange={(event) =>
                  setSettingsDraft({ ...settingsDraft, allowSignups: event.target.checked })
                }
              />
              Permitir registro de usuarios
            </label>
            <label className="check-row field--check">
              <input
                type="checkbox"
                checked={settingsDraft.requireEmailConfirmation}
                onChange={(event) =>
                  setSettingsDraft({
                    ...settingsDraft,
                    requireEmailConfirmation: event.target.checked
                  })
                }
              />
              Exigir confirmación de email
            </label>
            <div className="field">
              <label htmlFor="auth-settings-password">Longitud mínima de contraseña</label>
              <input
                id="auth-settings-password"
                type="number"
                min={6}
                max={128}
                value={settingsDraft.passwordMinLength}
                onChange={(event) =>
                  setSettingsDraft({ ...settingsDraft, passwordMinLength: event.target.value })
                }
              />
            </div>
            <div className="field">
              <label htmlFor="auth-settings-access">Vida del access token (min)</label>
              <input
                id="auth-settings-access"
                type="number"
                min={5}
                max={1440}
                value={settingsDraft.accessTokenLifetimeMinutes}
                onChange={(event) =>
                  setSettingsDraft({
                    ...settingsDraft,
                    accessTokenLifetimeMinutes: event.target.value
                  })
                }
              />
            </div>
            <div className="field">
              <label htmlFor="auth-settings-refresh">Vida del refresh token (días)</label>
              <input
                id="auth-settings-refresh"
                type="number"
                min={1}
                max={365}
                value={settingsDraft.refreshTokenLifetimeDays}
                onChange={(event) =>
                  setSettingsDraft({
                    ...settingsDraft,
                    refreshTokenLifetimeDays: event.target.value
                  })
                }
              />
            </div>
            <div className="field field--grow">
              <label htmlFor="auth-settings-site">Site URL</label>
              <input
                id="auth-settings-site"
                value={settingsDraft.siteUrl}
                placeholder="https://app.ejemplo.com"
                onChange={(event) =>
                  setSettingsDraft({ ...settingsDraft, siteUrl: event.target.value })
                }
              />
            </div>
            <div className="field field--grow">
              <label htmlFor="auth-settings-redirects">Redirect URLs (una por línea)</label>
              <textarea
                id="auth-settings-redirects"
                rows={3}
                value={settingsDraft.redirectUrls}
                placeholder={"https://app.ejemplo.com/auth/callback\n/auth/reset"}
                onChange={(event) =>
                  setSettingsDraft({ ...settingsDraft, redirectUrls: event.target.value })
                }
              />
            </div>
            <p className="leaf__subtitle">
              El envío de emails (SMTP), verificaciones e invitaciones quedan fuera de esta fase.
            </p>
            <button type="submit" className="button button--primary" disabled={busy}>
              {busy ? "Guardando…" : "Guardar configuración"}
            </button>
          </form>
        ) : (
          <p className="loading" role="status">Cargando configuración…</p>
        )
      ) : null}

      {tab === "audit" ? (
        <div className="leaf__group">
          <div>
            <form className="form form--inline" onSubmit={applyAuditSearch}>
              <div className="field field--grow">
                <label htmlFor="auth-audit-action">Acción</label>
                <input
                  id="auth-audit-action"
                  value={auditActionDraft}
                  placeholder="admin.user_created"
                  onChange={(event) => setAuditActionDraft(event.target.value)}
                />
              </div>
              <button type="submit" className="button button--small">Filtrar</button>
            </form>
          </div>

          {audit && audit.items.length === 0 ? (
            <div className="empty">
              <p className="empty__title">No hay eventos de autenticación</p>
              <p>Las acciones administrativas y los inicios de sesión se registran aquí.</p>
            </div>
          ) : audit ? (
            <>
              <div className="table-wrap">
                <table className="data-table data-table--dense">
                  <caption className="sr-only">Auditoría de autenticación</caption>
                  <thead>
                    <tr>
                      <th scope="col">Fecha</th>
                      <th scope="col">Usuario</th>
                      <th scope="col">Acción</th>
                      <th scope="col">Detalles</th>
                    </tr>
                  </thead>
                  <tbody>
                    {audit.items.map((entry) => (
                      <tr key={entry.id}>
                        <td data-label="Fecha" className="mono">{formatDate(entry.createdAt)}</td>
                        <td data-label="Usuario">{entry.userEmail ?? entry.userId ?? "—"}</td>
                        <td data-label="Acción" className="mono">{entry.action}</td>
                        <td data-label="Detalles">{entry.details ?? "—"}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <div className="pagination">
                <span className="muted">
                  {audit.total === 0
                    ? "0 eventos"
                    : `${(audit.page - 1) * audit.pageSize + 1}–${Math.min(
                        audit.page * audit.pageSize,
                        audit.total
                      )} de ${audit.total}`}
                </span>
                <div className="row-actions">
                  <button
                    type="button"
                    className="button button--small button--ghost"
                    disabled={audit.page <= 1}
                    onClick={() => setAuditQuery((current) => ({ ...current, page: current.page - 1 }))}
                  >
                    Anterior
                  </button>
                  <button
                    type="button"
                    className="button button--small button--ghost"
                    disabled={audit.page * audit.pageSize >= audit.total}
                    onClick={() => setAuditQuery((current) => ({ ...current, page: current.page + 1 }))}
                  >
                    Siguiente
                  </button>
                </div>
              </div>
            </>
          ) : (
            <p className="loading" role="status">Cargando auditoría…</p>
          )}
        </div>
      ) : null}

      <ConfirmDialog
        open={userToDelete !== null}
        title="Eliminar usuario"
        confirmLabel="Eliminar usuario"
        busy={busy}
        onClose={() => setUserToDelete(null)}
        onConfirm={() => void handleDeleteUser()}
      >
        <p>
          Se eliminará <span className="mono">{userToDelete?.email}</span> y sus sesiones.
          El historial de auditoría se conserva.
        </p>
      </ConfirmDialog>

      <ConfirmDialog
        open={roleToDelete !== null}
        title="Eliminar rol"
        confirmLabel="Eliminar rol"
        busy={busy}
        onClose={() => setRoleToDelete(null)}
        onConfirm={() => void handleDeleteRole()}
      >
        <p>
          Se eliminará el rol <span className="mono">{roleToDelete?.name}</span> y sus asignaciones.
        </p>
      </ConfirmDialog>

      <ConfirmDialog
        open={permissionToDelete !== null}
        title="Eliminar permiso"
        confirmLabel="Eliminar permiso"
        busy={busy}
        onClose={() => setPermissionToDelete(null)}
        onConfirm={() => void handleDeletePermission()}
      >
        <p>Se eliminará el permiso <span className="mono">{permissionToDelete?.name}</span>.</p>
      </ConfirmDialog>
    </section>
  );
}
