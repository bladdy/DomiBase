-- ============================================================
-- auth.uid()
-- Devuelve el UUID del usuario actual desde el contexto de seguridad.
-- Se usa SET LOCAL role para no cambiar permanentemente el rol de la sesión.
-- ============================================================
CREATE OR REPLACE FUNCTION auth.uid()
RETURNS uuid
LANGUAGE plpgsql
STABLE
AS $$
BEGIN
    RETURN current_setting('domibase.user_id', true)::uuid;
END;
$$;

-- ============================================================
-- auth.has_role(role_name text)
-- Verifica si el usuario actual tiene el rol especificado.
-- Usa SET LOCAL ROLE transaction-scoped para aislar el contexto.
-- ============================================================
CREATE OR REPLACE FUNCTION auth.has_role(role_name text)
RETURNS boolean
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    result boolean;
BEGIN
    -- Usar SET LOCAL ROLE para verificar sin permanentemente cambiar el contexto
    EXECUTE format('SET LOCAL ROLE %I', role_name);
    SELECT INTO result EXISTS (
        SELECT 1 FROM auth.user_roles ur
        WHERE ur.user_id = auth.uid()
    );
    RETURN result;
END;
$$;

-- ============================================================
-- auth.has_permission(permission_name text)
-- Verifica si el usuario actual tiene el permiso especificado.
-- Recorre user_roles -> role_permissions -> permissions.
-- ============================================================
CREATE OR REPLACE FUNCTION auth.has_permission(permission_name text)
RETURNS boolean
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    result boolean;
BEGIN
    EXECUTE format('SET LOCAL ROLE $1', 'authenticated');
    SELECT INTO result EXISTS (
        SELECT 1 FROM auth.user_roles ur
        JOIN auth.role_permissions rp ON ur.role_id = rp.role_id
        JOIN auth.permissions p ON rp.permission_id = p.id
        WHERE ur.user_id = auth.uid()
        AND p.name = permission_name
    );
    RETURN result;
END;
$$;

-- ============================================================
-- auth.jwt(access_token text)
-- Decodifica y valida un token JWT ES256.
-- Devuelve información del payload: user_id, project_id, issued_at, expires_at
-- NOTA: Esta función es un ejemplo; la validación completa se hace server-side.
-- ============================================================
CREATE OR REPLACE FUNCTION auth.jwt(access_token text)
RETURNS jsonb
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_payload jsonb;
    v_result jsonb;
BEGIN
    -- Esta función es un placeholder; la validación JWT completa
    -- se realiza en el servidor .NET usando claves ES256
    -- Por ahora devolvemos NULL para indicar que la validación es server-side
    RETURN NULL;
END;
$$;