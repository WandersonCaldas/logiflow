-- LogiFlow · segurança de banco (idempotente). Executado pelo migrator após as migrations, na mesma transação.
-- Contexto por transação: set_config(..., true) com app.account_id, app.membership_id, app.tenant_id, app.client_id,
-- app.portal (admin|client|system), app.branch_ids (CSV), app.all_branches ('1'|'0'). Ausente ou inválido nega acesso.

-- ---------------------------------------------------------------- funções de contexto
CREATE OR REPLACE FUNCTION sys.ctx_uuid(p_name text) RETURNS uuid
LANGUAGE plpgsql STABLE SET search_path = pg_catalog, pg_temp AS $$
DECLARE v text := NULLIF(current_setting(p_name, true), '');
BEGIN
  IF v IS NULL THEN RETURN NULL; END IF;
  RETURN v::uuid;
EXCEPTION WHEN invalid_text_representation THEN RETURN NULL;
END $$;

CREATE OR REPLACE FUNCTION sys.ctx_tenant() RETURNS uuid LANGUAGE sql STABLE
SET search_path = pg_catalog, pg_temp AS $$ SELECT sys.ctx_uuid('app.tenant_id') $$;
CREATE OR REPLACE FUNCTION sys.ctx_account() RETURNS uuid LANGUAGE sql STABLE
SET search_path = pg_catalog, pg_temp AS $$ SELECT sys.ctx_uuid('app.account_id') $$;
CREATE OR REPLACE FUNCTION sys.ctx_membership() RETURNS uuid LANGUAGE sql STABLE
SET search_path = pg_catalog, pg_temp AS $$ SELECT sys.ctx_uuid('app.membership_id') $$;
CREATE OR REPLACE FUNCTION sys.ctx_client() RETURNS uuid LANGUAGE sql STABLE
SET search_path = pg_catalog, pg_temp AS $$ SELECT sys.ctx_uuid('app.client_id') $$;
CREATE OR REPLACE FUNCTION sys.ctx_portal() RETURNS text LANGUAGE sql STABLE
SET search_path = pg_catalog, pg_temp AS $$
  SELECT CASE current_setting('app.portal', true) WHEN 'admin' THEN 'admin' WHEN 'client' THEN 'client'
         WHEN 'system' THEN 'system' ELSE NULL END $$;

-- Cliente: no portal cliente exige igualdade com o cliente do vínculo; administrativo e sistema não filtram por cliente.
CREATE OR REPLACE FUNCTION sys.client_ok(p_client uuid) RETURNS boolean LANGUAGE sql STABLE
SET search_path = pg_catalog, pg_temp AS $$
  SELECT CASE sys.ctx_portal()
    WHEN 'admin' THEN true
    WHEN 'system' THEN true
    WHEN 'client' THEN p_client IS NOT NULL AND p_client = sys.ctx_client()
    ELSE false END $$;

-- Filial: administrativo limitado às filiais do vínculo/sessão, salvo grant global; linhas sem filial são de nível empresa.
CREATE OR REPLACE FUNCTION sys.branch_ok(p_branch uuid) RETURNS boolean LANGUAGE plpgsql STABLE
SET search_path = pg_catalog, pg_temp AS $$
DECLARE v text;
BEGIN
  IF sys.ctx_portal() IS NULL THEN RETURN false; END IF;
  IF sys.ctx_portal() IN ('client', 'system') THEN RETURN true; END IF;
  IF p_branch IS NULL THEN RETURN true; END IF;
  IF current_setting('app.all_branches', true) = '1' THEN RETURN true; END IF;
  v := NULLIF(current_setting('app.branch_ids', true), '');
  IF v IS NULL THEN RETURN false; END IF;
  RETURN p_branch = ANY (string_to_array(v, ',')::uuid[]);
EXCEPTION WHEN invalid_text_representation THEN RETURN false;
END $$;

CREATE OR REPLACE FUNCTION sys.is_admin() RETURNS boolean LANGUAGE sql STABLE
SET search_path = pg_catalog, pg_temp AS $$ SELECT sys.ctx_portal() IN ('admin', 'system') $$;

-- ---------------------------------------------------------------- RLS habilitado e forçado em todas as tabelas
DO $$
DECLARE r record;
BEGIN
  FOR r IN SELECT n.nspname, c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
           WHERE c.relkind = 'r' AND n.nspname IN ('org','cfg','iam','sys','io','audit')
  LOOP
    EXECUTE format('ALTER TABLE %I.%I ENABLE ROW LEVEL SECURITY', r.nspname, r.relname);
    EXECUTE format('ALTER TABLE %I.%I FORCE ROW LEVEL SECURITY', r.nspname, r.relname);
  END LOOP;
END $$;

-- Recria políticas de forma idempotente
DO $$
DECLARE r record;
BEGIN
  FOR r IN SELECT schemaname, tablename, policyname FROM pg_policies
           WHERE schemaname IN ('org','cfg','iam','sys','io','audit')
  LOOP
    EXECUTE format('DROP POLICY %I ON %I.%I', r.policyname, r.schemaname, r.tablename);
  END LOOP;
END $$;

-- org
CREATE POLICY p_scope ON org.tenant USING (id = sys.ctx_tenant()) WITH CHECK (id = sys.ctx_tenant());
CREATE POLICY p_scope ON org.branch
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(id));
CREATE POLICY p_scope ON org.depot
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON org.client
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());
CREATE POLICY p_scope ON org.client_branch
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());

-- cfg
CREATE POLICY p_scope ON cfg.calendar USING (tenant_id = sys.ctx_tenant())
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());
CREATE POLICY p_scope ON cfg.settings_version USING (tenant_id = sys.ctx_tenant())
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());

-- iam: conta própria sempre; membros do tenant (no cliente, só do próprio cliente) apenas para leitura.
CREATE POLICY p_read ON iam.user_account FOR SELECT USING (
  id = sys.ctx_account() OR EXISTS (
    SELECT 1 FROM iam.membership m
    WHERE m.account_id = user_account.id AND m.tenant_id = sys.ctx_tenant() AND sys.client_ok(m.client_id)));
CREATE POLICY p_insert ON iam.user_account FOR INSERT WITH CHECK (id = sys.ctx_account());
CREATE POLICY p_update ON iam.user_account FOR UPDATE USING (id = sys.ctx_account()) WITH CHECK (id = sys.ctx_account());

CREATE POLICY p_scope ON iam.role
  USING (tenant_id = sys.ctx_tenant() AND (sys.is_admin()
         OR (sys.ctx_portal() = 'client' AND realm = 'client' AND (client_id IS NULL OR client_id = sys.ctx_client()))))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());

CREATE POLICY p_own ON iam.membership FOR SELECT USING (account_id = sys.ctx_account());
CREATE POLICY p_scope ON iam.membership
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id));

CREATE POLICY p_own ON iam.membership_branch FOR SELECT USING (
  membership_id IN (SELECT id FROM iam.membership WHERE account_id = sys.ctx_account()));
CREATE POLICY p_scope ON iam.membership_branch
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin())
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());

CREATE POLICY p_own ON iam.session USING (account_id = sys.ctx_account()) WITH CHECK (account_id = sys.ctx_account());

CREATE POLICY p_scope ON iam.challenge
  USING ((tenant_id IS NOT NULL AND tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id))
         OR (account_id IS NOT NULL AND account_id = sys.ctx_account()))
  WITH CHECK ((tenant_id IS NOT NULL AND tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id))
         OR (tenant_id IS NULL AND account_id IS NOT NULL AND account_id = sys.ctx_account()));

-- sys / io
CREATE POLICY p_scope ON sys.idempotency
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id));
CREATE POLICY p_scope ON sys.business_sequence
  USING (tenant_id = sys.ctx_tenant() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.branch_ok(branch_id));
CREATE POLICY p_insert ON sys.security_event FOR INSERT WITH CHECK (true);
CREATE POLICY p_scope ON sys.event_receipt
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON sys.outbox
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON sys.job
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON sys.job_item
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id));
-- Notificação: somente o destinatário (ou o worker de sistema que as produz).
CREATE POLICY p_scope ON sys.notification
  USING (tenant_id = sys.ctx_tenant() AND (member_id = sys.ctx_membership() OR sys.ctx_portal() = 'system'))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND (member_id = sys.ctx_membership() OR sys.ctx_portal() = 'system'));
CREATE POLICY p_scope ON sys.notification_preference
  USING (tenant_id = sys.ctx_tenant() AND (member_id = sys.ctx_membership() OR sys.ctx_portal() = 'system'))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND member_id = sys.ctx_membership());
CREATE POLICY p_scope ON sys.notification_delivery
  USING (tenant_id = sys.ctx_tenant() AND sys.ctx_portal() = 'system')
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.ctx_portal() = 'system');
CREATE POLICY p_scope ON io.file_asset
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id));

-- audit: append-only; leitura administrativa do próprio tenant
CREATE POLICY p_read ON audit.entry FOR SELECT USING (tenant_id = sys.ctx_tenant() AND sys.ctx_portal() = 'admin');
CREATE POLICY p_insert ON audit.entry FOR INSERT WITH CHECK (tenant_id IS NULL OR tenant_id = sys.ctx_tenant());

-- ---------------------------------------------------------------- rotinas estreitas (SECURITY DEFINER)
-- Login: busca por e-mail normalizado sem enumerar tenants.
CREATE OR REPLACE FUNCTION iam.fn_account_by_email(p_email text)
RETURNS TABLE (id uuid, password_hash text, active boolean, mfa_enabled boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  SELECT a.id, a.password_hash, a.active, a.totp_secret IS NOT NULL
  FROM iam.user_account a WHERE a.email_norm = p_email $$;

-- Refresh: localiza a sessão pelo hash corrente ou anterior (reuso detectado).
CREATE OR REPLACE FUNCTION iam.fn_session_by_refresh(p_hash text)
RETURNS TABLE (id uuid, account_id uuid, family_id uuid, reused boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  SELECT s.id, s.account_id, s.family_id, s.refresh_hash <> p_hash
  FROM iam.session s WHERE s.refresh_hash = p_hash OR s.previous_refresh_hash = p_hash
  LIMIT 1 $$;

-- Contextos da conta corrente (app.account_id), apenas vínculos ativos em tenants/clientes ativos.
CREATE OR REPLACE FUNCTION iam.fn_my_contexts()
RETURNS TABLE (membership_id uuid, tenant_id uuid, tenant_name text, realm text, client_id uuid, client_name text,
               all_branches boolean, branches jsonb, role_id uuid, role_code text, auth_revision bigint)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  SELECT m.id, t.id, t.display_name, r.realm, c.id, c.name, m.all_branches,
         COALESCE((SELECT jsonb_agg(jsonb_build_object('id', b.id, 'name', b.name) ORDER BY b.name)
                   FROM org.branch b
                   WHERE b.tenant_id = m.tenant_id AND b.active AND r.realm = 'admin'
                     AND (m.all_branches OR EXISTS (SELECT 1 FROM iam.membership_branch mb
                          WHERE mb.membership_id = m.id AND mb.branch_id = b.id))), '[]'::jsonb),
         r.id, r.base_code, m.auth_revision
  FROM iam.membership m
  JOIN org.tenant t ON t.id = m.tenant_id AND t.active
  JOIN iam.role r ON r.id = m.role_id AND r.tenant_id = m.tenant_id AND r.active
  LEFT JOIN org.client c ON c.id = m.client_id AND c.tenant_id = m.tenant_id
  WHERE m.account_id = sys.ctx_account() AND m.active
    AND (m.client_id IS NULL OR (c.active AND c.portal_enabled))
  ORDER BY t.display_name, c.name NULLS FIRST $$;

-- Desafios por token (convite, redefinição) sem contexto prévio.
CREATE OR REPLACE FUNCTION iam.fn_find_challenge(p_kind text, p_hash text)
RETURNS TABLE (id uuid, tenant_id uuid, client_id uuid, account_id uuid, email_norm text,
               expires_at timestamptz, consumed_at timestamptz, revoked_at timestamptz)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  SELECT c.id, c.tenant_id, c.client_id, c.account_id, c.email_norm, c.expires_at, c.consumed_at, c.revoked_at
  FROM iam.challenge c WHERE c.kind = p_kind AND c.token_hash = p_hash $$;

-- Recuperação manual (M02): o vínculo-alvo precisa ser visível ao ator (tenant e cliente do contexto) e a conta não
-- pode ter outros vínculos, pois a credencial é global. Responde apenas sim/não; falso para alvo fora do escopo.
CREATE OR REPLACE FUNCTION iam.fn_account_exclusive_to(p_membership uuid)
RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  SELECT COALESCE((
    SELECT NOT EXISTS (SELECT 1 FROM iam.membership o WHERE o.account_id = t.account_id AND o.id <> t.id)
    FROM iam.membership t
    WHERE t.id = p_membership AND t.tenant_id = sys.ctx_tenant()
      AND sys.ctx_portal() IN ('admin', 'client') AND sys.client_ok(t.client_id)), false) $$;

-- Leasing global: retorna apenas identificadores mínimos; processamento ocorre no escopo do tenant.
CREATE OR REPLACE FUNCTION sys.fn_lease_jobs(p_limit int, p_lease_seconds int)
RETURNS TABLE (id uuid, tenant_id uuid)
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  UPDATE sys.job j SET lease_until = now() + make_interval(secs => p_lease_seconds),
                       status = 'running', attempts = j.attempts + 1
  WHERE j.id IN (SELECT x.id FROM sys.job x
                 WHERE (x.status = 'queued' AND x.available_at <= now())
                    OR (x.status = 'running' AND x.lease_until < now())
                 ORDER BY x.available_at LIMIT p_limit FOR UPDATE SKIP LOCKED)
  RETURNING j.id, j.tenant_id $$;

CREATE OR REPLACE FUNCTION sys.fn_lease_outbox(p_limit int, p_lease_seconds int)
RETURNS TABLE (id uuid, tenant_id uuid)
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  UPDATE sys.outbox o SET lease_until = now() + make_interval(secs => p_lease_seconds), state = 'processing'
  WHERE o.id IN (SELECT x.id FROM sys.outbox x
                 WHERE (x.state = 'pending' AND x.available_at <= now())
                    OR (x.state = 'processing' AND x.lease_until < now())
                 ORDER BY x.available_at LIMIT p_limit FOR UPDATE SKIP LOCKED)
  RETURNING o.id, o.tenant_id $$;

CREATE OR REPLACE FUNCTION sys.fn_lease_deliveries(p_limit int, p_lease_seconds int)
RETURNS TABLE (id uuid, tenant_id uuid)
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  UPDATE sys.notification_delivery d SET retry_at = now() + make_interval(secs => p_lease_seconds),
                                         state = 'sending', updated_at = now()
  WHERE d.id IN (SELECT x.id FROM sys.notification_delivery x
                 WHERE x.state IN ('pending', 'retry', 'sending') AND (x.retry_at IS NULL OR x.retry_at <= now())
                 ORDER BY x.created_at LIMIT p_limit FOR UPDATE SKIP LOCKED)
  RETURNING d.id, d.tenant_id $$;

-- Arquivos pendentes de varredura (worker de quarentena).
CREATE OR REPLACE FUNCTION io.fn_pending_scans(p_limit int)
RETURNS TABLE (id uuid, tenant_id uuid)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  SELECT f.id, f.tenant_id FROM io.file_asset f WHERE f.state = 'quarantined'
  ORDER BY f.created_at LIMIT p_limit $$;

-- M23 · leasing com relógio da aplicação (p_now, relógio injetável) e recuperação de lease vencida.
CREATE OR REPLACE FUNCTION sys.fn_lease_jobs(p_limit int, p_lease_seconds int, p_now timestamptz)
RETURNS TABLE (id uuid, tenant_id uuid)
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  UPDATE sys.job j SET lease_until = p_now + make_interval(secs => p_lease_seconds),
                       status = 'running', attempts = j.attempts + 1
  WHERE j.id IN (SELECT x.id FROM sys.job x
                 WHERE (x.status = 'queued' AND x.available_at <= p_now)
                    OR (x.status = 'running' AND x.lease_until < p_now)
                 ORDER BY x.available_at LIMIT p_limit FOR UPDATE SKIP LOCKED)
  RETURNING j.id, j.tenant_id $$;

CREATE OR REPLACE FUNCTION sys.fn_lease_outbox(p_limit int, p_lease_seconds int, p_now timestamptz)
RETURNS TABLE (id uuid, tenant_id uuid)
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  UPDATE sys.outbox o SET lease_until = p_now + make_interval(secs => p_lease_seconds), state = 'processing'
  WHERE o.id IN (SELECT x.id FROM sys.outbox x
                 WHERE (x.state = 'pending' AND x.available_at <= p_now)
                    OR (x.state = 'processing' AND x.lease_until < p_now)
                 ORDER BY x.available_at LIMIT p_limit FOR UPDATE SKIP LOCKED)
  RETURNING o.id, o.tenant_id $$;

-- Entregas externas: lease em retry_at. Lease 'sending' vencida é devolvida com recovered = true (confirmação
-- ambígua: o chamador marca como indeterminada e não reenvia).
CREATE OR REPLACE FUNCTION sys.fn_lease_deliveries(p_limit int, p_lease_seconds int, p_now timestamptz)
RETURNS TABLE (id uuid, tenant_id uuid, recovered boolean)
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  WITH picked AS (
    SELECT x.id, x.state = 'sending' AS recovered FROM sys.notification_delivery x
    WHERE x.state IN ('pending', 'retry', 'sending') AND (x.retry_at IS NULL OR x.retry_at <= p_now)
    ORDER BY x.created_at LIMIT p_limit FOR UPDATE SKIP LOCKED)
  UPDATE sys.notification_delivery d SET retry_at = p_now + make_interval(secs => p_lease_seconds),
                                         state = 'sending', updated_at = p_now
  FROM picked WHERE d.id = picked.id
  RETURNING d.id, d.tenant_id, picked.recovered $$;

-- Varredura de quarentena com lease (scan_after) para não repetir trabalho concorrente.
CREATE OR REPLACE FUNCTION io.fn_lease_scans(p_limit int, p_lease_seconds int, p_now timestamptz)
RETURNS TABLE (id uuid, tenant_id uuid)
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  UPDATE io.file_asset f SET scan_after = p_now + make_interval(secs => p_lease_seconds)
  WHERE f.id IN (SELECT x.id FROM io.file_asset x
                 WHERE x.state = 'quarantined' AND (x.scan_after IS NULL OR x.scan_after <= p_now)
                 ORDER BY x.created_at LIMIT p_limit FOR UPDATE SKIP LOCKED)
  RETURNING f.id, f.tenant_id $$;

-- Expiração de resultados de jobs (TTL por finalidade): retorna somente identificadores mínimos.
CREATE OR REPLACE FUNCTION sys.fn_expire_jobs(p_limit int, p_now timestamptz)
RETURNS TABLE (id uuid, tenant_id uuid)
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  SELECT x.id, x.tenant_id FROM sys.job x
  WHERE x.status IN ('completed', 'partial', 'failed') AND x.expires_at IS NOT NULL AND x.expires_at <= p_now
  ORDER BY x.expires_at LIMIT p_limit $$;

-- ---------------------------------------------------------------- privilégios do runtime
REVOKE ALL ON ALL FUNCTIONS IN SCHEMA iam, sys, io FROM PUBLIC;
GRANT USAGE ON SCHEMA org, cfg, iam, sys, io, audit TO logiflow_runtime;
GRANT EXECUTE ON FUNCTION sys.ctx_uuid(text), sys.ctx_tenant(), sys.ctx_account(), sys.ctx_membership(),
  sys.ctx_client(), sys.ctx_portal(), sys.client_ok(uuid), sys.branch_ok(uuid), sys.is_admin(),
  iam.fn_account_by_email(text), iam.fn_session_by_refresh(text), iam.fn_my_contexts(),
  iam.fn_find_challenge(text, text), iam.fn_account_exclusive_to(uuid), sys.fn_lease_jobs(int, int), sys.fn_lease_outbox(int, int),
  sys.fn_lease_deliveries(int, int), io.fn_pending_scans(int),
  sys.fn_lease_jobs(int, int, timestamptz), sys.fn_lease_outbox(int, int, timestamptz),
  sys.fn_lease_deliveries(int, int, timestamptz), io.fn_lease_scans(int, int, timestamptz),
  sys.fn_expire_jobs(int, timestamptz) TO logiflow_runtime;

REVOKE ALL ON ALL TABLES IN SCHEMA org, cfg, iam, sys, io, audit FROM logiflow_runtime;
GRANT SELECT, INSERT, UPDATE ON ALL TABLES IN SCHEMA org, cfg, iam, sys, io TO logiflow_runtime;
GRANT DELETE ON iam.membership_branch, org.client_branch, sys.idempotency TO logiflow_runtime;
REVOKE SELECT, UPDATE ON sys.security_event FROM logiflow_runtime;
GRANT SELECT, INSERT ON audit.entry TO logiflow_runtime;
-- Runtime só lê o histórico de migrations (readiness confere versão do schema).
REVOKE ALL ON TABLE public."__EFMigrationsHistory" FROM logiflow_runtime;
GRANT SELECT ON TABLE public."__EFMigrationsHistory" TO logiflow_runtime;

-- ================================================================ PK-03 · cadastros, frota, cobertura, serviços e M25
-- Tabelas novas em org/cfg já recebem ENABLE/FORCE RLS, limpeza de políticas e grants pelos laços acima; o schema sla
-- (política de SLA persistida no PK-03) é tratado aqui de forma idempotente.

-- Agenda (T/C): portal cliente só o próprio cliente; administrativo no tenant (alcance por filial aplicado no serviço).
CREATE POLICY p_scope ON org.recipient
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id));
CREATE POLICY p_scope ON org.recipient_address
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id));

-- Frota: somente administrativo; veículo e janela pela filial; entregador por vínculo (filtro de filial no serviço).
CREATE POLICY p_scope ON org.courier
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin())
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());
CREATE POLICY p_scope ON org.courier_branch
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin())
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON org.vehicle
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON org.availability
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));

-- Cobertura: administrativo pela filial; no portal cliente, leitura das áreas das filiais vinculadas ao próprio cliente.
CREATE POLICY p_scope ON org.area
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_client_read ON org.area FOR SELECT USING (
  tenant_id = sys.ctx_tenant() AND sys.ctx_portal() = 'client' AND active AND EXISTS (
    SELECT 1 FROM org.client_branch cb
    WHERE cb.tenant_id = area.tenant_id AND cb.client_id = sys.ctx_client() AND cb.branch_id = area.branch_id));

-- Catálogos do tenant (leitura em ambos os portais; escrita administrativa).
CREATE POLICY p_scope ON org.service_version USING (tenant_id = sys.ctx_tenant())
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());
CREATE POLICY p_scope ON cfg.reason USING (tenant_id = sys.ctx_tenant())
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());
CREATE POLICY p_scope ON cfg.reason_history USING (tenant_id = sys.ctx_tenant())
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());

ALTER TABLE sla.policy ENABLE ROW LEVEL SECURITY;
ALTER TABLE sla.policy FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS p_scope ON sla.policy;
CREATE POLICY p_scope ON sla.policy USING (tenant_id = sys.ctx_tenant())
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());

-- Portal cliente: filiais vinculadas ao próprio cliente com fuso e calendário (consulta de elegibilidade, EP-06-05),
-- sem abrir org.branch ao portal. Responde apenas no contexto cliente.
CREATE OR REPLACE FUNCTION org.fn_client_branches()
RETURNS TABLE (branch_id uuid, timezone text, calendar_id uuid, active boolean, is_default boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  SELECT b.id, b.timezone, b.calendar_id, b.active, c.default_branch_id = b.id
  FROM org.client c
  JOIN org.client_branch cb ON cb.tenant_id = c.tenant_id AND cb.client_id = c.id
  JOIN org.branch b ON b.tenant_id = cb.tenant_id AND b.id = cb.branch_id
  WHERE sys.ctx_portal() = 'client' AND c.tenant_id = sys.ctx_tenant() AND c.id = sys.ctx_client() $$;

REVOKE ALL ON FUNCTION org.fn_client_branches() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION org.fn_client_branches() TO logiflow_runtime;
GRANT USAGE ON SCHEMA sla TO logiflow_runtime;
REVOKE ALL ON ALL TABLES IN SCHEMA sla FROM logiflow_runtime;
GRANT SELECT, INSERT, UPDATE ON ALL TABLES IN SCHEMA sla TO logiflow_runtime;
GRANT DELETE ON org.courier_branch TO logiflow_runtime;
-- Histórico de motivos é append-only.
REVOKE UPDATE ON cfg.reason_history FROM logiflow_runtime;
-- ================================================================ PK-12 · M24 (trilha, privacidade e retenção)
-- Leitura da trilha também restrita às filiais do vínculo (RN-24-02); entradas sem filial são de nível empresa.
DROP POLICY IF EXISTS p_read ON audit.entry;
CREATE POLICY p_read ON audit.entry FOR SELECT
  USING (tenant_id = sys.ctx_tenant() AND sys.ctx_portal() = 'admin' AND sys.branch_ok(branch_id));

-- Casos de privacidade, linha do tempo e retenção legal: somente portal administrativo do tenant (ou sistema).
CREATE POLICY p_scope ON audit.privacy_case
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin())
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());
CREATE POLICY p_read ON audit.privacy_action FOR SELECT USING (tenant_id = sys.ctx_tenant() AND sys.is_admin());
CREATE POLICY p_insert ON audit.privacy_action FOR INSERT WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());
CREATE POLICY p_scope ON audit.legal_hold
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin())
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());

-- Anonimização da identidade global de um membro (M24 · eliminação): somente no portal administrativo, para conta com
-- vínculo no tenant do contexto e sem vínculo em outra empresa. Mantém o ID (chaves e trilha preservadas), retira
-- e-mail, nome e credenciais, revoga sessões e convites pendentes. Responde apenas sim/não.
CREATE OR REPLACE FUNCTION iam.fn_anonymize_tenant_account(p_account uuid, p_placeholder text)
RETURNS boolean
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE v_email text;
BEGIN
  IF sys.ctx_tenant() IS NULL OR sys.ctx_portal() IS DISTINCT FROM 'admin' THEN RETURN false; END IF;
  IF p_placeholder IS NULL OR p_placeholder NOT LIKE 'anonimo-%@anonimizado.invalid' THEN RETURN false; END IF;
  IF NOT EXISTS (SELECT 1 FROM iam.membership m WHERE m.account_id = p_account AND m.tenant_id = sys.ctx_tenant()) THEN
    RETURN false;
  END IF;
  IF EXISTS (SELECT 1 FROM iam.membership m WHERE m.account_id = p_account AND m.tenant_id <> sys.ctx_tenant()) THEN
    RETURN false;
  END IF;
  SELECT a.email_norm INTO v_email FROM iam.user_account a WHERE a.id = p_account;
  UPDATE iam.user_account
     SET name = 'Titular anonimizado', email_norm = p_placeholder, password_hash = '!', totp_secret = NULL,
         totp_pending_secret = NULL, totp_pending_expires_at = NULL, recovery_hashes = '{}', active = false,
         version = version + 1, updated_at = now()
   WHERE id = p_account;
  UPDATE iam.session SET revoked_at = now(), revoke_reason = 'anonimizacao'
   WHERE account_id = p_account AND revoked_at IS NULL;
  UPDATE iam.challenge
     SET email_norm = p_placeholder, protected_payload = NULL, revoked_at = COALESCE(revoked_at, now()),
         revoke_reason = COALESCE(revoke_reason, 'anonimizacao')
   WHERE account_id = p_account OR (tenant_id = sys.ctx_tenant() AND email_norm = v_email);
  RETURN true;
END $$;

REVOKE ALL ON FUNCTION iam.fn_anonymize_tenant_account(uuid, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION iam.fn_anonymize_tenant_account(uuid, text) TO logiflow_runtime;
-- Linha do tempo é append-only; casos e retenções legais são versionados (sem DELETE).
GRANT SELECT, INSERT, UPDATE ON audit.privacy_case, audit.legal_hold TO logiflow_runtime;
GRANT SELECT, INSERT ON audit.privacy_action TO logiflow_runtime;
-- ================================================================ PK-05 · M07 (tarifas, cotações, snapshots e ajustes)
-- Schema billing fora dos laços gerais: RLS habilitado/forçado e políticas recriadas aqui de forma idempotente.
ALTER TABLE billing.tariff ENABLE ROW LEVEL SECURITY;
ALTER TABLE billing.tariff FORCE ROW LEVEL SECURITY;
ALTER TABLE billing.quote ENABLE ROW LEVEL SECURITY;
ALTER TABLE billing.quote FORCE ROW LEVEL SECURITY;
ALTER TABLE billing.quote_snapshot ENABLE ROW LEVEL SECURITY;
ALTER TABLE billing.quote_snapshot FORCE ROW LEVEL SECURITY;
ALTER TABLE billing.price_adjustment ENABLE ROW LEVEL SECURITY;
ALTER TABLE billing.price_adjustment FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS p_scope ON billing.tariff;
DROP POLICY IF EXISTS p_scope ON billing.quote;
DROP POLICY IF EXISTS p_scope ON billing.quote_snapshot;
DROP POLICY IF EXISTS p_scope ON billing.price_adjustment;

-- Tarifas e cotações: somente administrativo; linhas sem filial (tarifa geral) são de nível empresa.
CREATE POLICY p_scope ON billing.tariff
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON billing.quote
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
-- Snapshot e ajustes (T/B/C): leitura também no portal cliente do próprio cliente (projeções financeiras do PK-04/PK-10);
-- escrita somente administrativa.
CREATE POLICY p_scope ON billing.quote_snapshot
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON billing.price_adjustment
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));

GRANT USAGE ON SCHEMA billing TO logiflow_runtime;
REVOKE ALL ON billing.tariff, billing.quote, billing.quote_snapshot, billing.price_adjustment FROM logiflow_runtime;
GRANT SELECT, INSERT, UPDATE ON billing.tariff TO logiflow_runtime;
-- Cotação expurgada após o TTL (retenção tarifas.cotacao).
GRANT SELECT, INSERT, DELETE ON billing.quote TO logiflow_runtime;
-- Snapshot sem update financeiro ordinário.
GRANT SELECT, INSERT ON billing.quote_snapshot TO logiflow_runtime;
-- Ajuste: estado atualizado pelo faturamento (PK-10); valor e motivo imutáveis por convenção do serviço.
GRANT SELECT, INSERT, UPDATE ON billing.price_adjustment TO logiflow_runtime;
-- ================================================================ PK-04 · M09/M10/M11, custódia mínima, reserva de frota e relógio de SLA
-- Schema ops fora dos laços gerais: RLS habilitado/forçado e políticas recriadas aqui de forma idempotente. sla.clock
-- recebe os grants do bloco PK-03 (todas as tabelas de sla); io.operational_document recebe ENABLE/FORCE e grants dos
-- laços gerais e a política abaixo.
ALTER TABLE ops.shipment ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.shipment FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.volume ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.volume FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.shipment_event ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.shipment_event FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.volume_branch_access ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.volume_branch_access FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.movement ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.movement FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.pickup ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.pickup FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.pickup_shipment ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.pickup_shipment FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.pickup_event ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.pickup_event FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.route_reservation ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.route_reservation FORCE ROW LEVEL SECURITY;
ALTER TABLE sla.clock ENABLE ROW LEVEL SECURITY;
ALTER TABLE sla.clock FORCE ROW LEVEL SECURITY;

DO $$
DECLARE r record;
BEGIN
  FOR r IN SELECT schemaname, tablename, policyname FROM pg_policies
           WHERE schemaname = 'ops' OR (schemaname = 'sla' AND tablename = 'clock')
  LOOP
    EXECUTE format('DROP POLICY %I ON %I.%I', r.policyname, r.schemaname, r.tablename);
  END LOOP;
END $$;

-- Manejo por filial (RN-10-04): linhas de acesso concedidas pela transação de movimento; somente administrativo.
CREATE POLICY p_scope ON ops.volume_branch_access
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin())
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());

-- Encomenda, volume e livro de eventos: filial comercial no alcance, ou filial com manejo ativo de algum volume
-- (transferência recebida); no portal cliente, somente o próprio cliente.
CREATE POLICY p_scope ON ops.shipment
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = shipment.tenant_id AND a.shipment_id = shipment.id AND a.active_handling AND sys.branch_ok(a.branch_id)))))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = shipment.tenant_id AND a.shipment_id = shipment.id AND a.active_handling AND sys.branch_ok(a.branch_id)))));
CREATE POLICY p_scope ON ops.volume
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = volume.tenant_id AND a.volume_id = volume.id AND a.active_handling AND sys.branch_ok(a.branch_id)))))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = volume.tenant_id AND a.volume_id = volume.id AND a.active_handling AND sys.branch_ok(a.branch_id)))));
CREATE POLICY p_scope ON ops.shipment_event
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = shipment_event.tenant_id AND a.shipment_id = shipment_event.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = shipment_event.tenant_id AND a.shipment_id = shipment_event.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))));

-- Movimentos de posse: somente administrativo, pela filial do movimento (origem ou destino) ou pela filial comercial;
-- custódia de terceiro depósito não aparece para a filial que só recebeu um volume (TE-10-03).
CREATE POLICY p_scope ON ops.movement
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND (sys.branch_ok(branch_id) OR sys.branch_ok(from_branch_id) OR EXISTS (
    SELECT 1 FROM ops.shipment s WHERE s.tenant_id = movement.tenant_id AND s.id = movement.shipment_id AND sys.branch_ok(s.branch_id))))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin());

-- Coletas (T/B/C).
CREATE POLICY p_scope ON ops.pickup
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON ops.pickup_shipment
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON ops.pickup_event
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id));

-- Reserva de frota e relógio de SLA.
CREATE POLICY p_scope ON ops.route_reservation
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON sla.clock
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id));

-- Documentos operacionais: somente administrativo, pela filial comercial.
CREATE POLICY p_scope ON io.operational_document
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));

GRANT USAGE ON SCHEMA ops TO logiflow_runtime;
REVOKE ALL ON ALL TABLES IN SCHEMA ops FROM logiflow_runtime;
GRANT SELECT, INSERT, UPDATE ON ops.shipment, ops.volume, ops.volume_branch_access, ops.pickup, ops.pickup_shipment,
  ops.route_reservation TO logiflow_runtime;
-- Volumes de pedido ainda solicitado podem ser removidos na alteração (EP-10-04).
GRANT DELETE ON ops.volume TO logiflow_runtime;
-- Livros de eventos e movimentos de posse são append-only.
GRANT SELECT, INSERT ON ops.shipment_event, ops.pickup_event, ops.movement TO logiflow_runtime;
-- ================================================================ PK-06 · M08 importação, validação e lotes
-- io.import_batch / io.import_row recebem ENABLE/FORCE e SELECT/INSERT/UPDATE dos laços gerais do schema io. Escopo
-- T/B/C (linha materializa filial e cliente do lote). DELETE somente nas linhas: a validação retentada refaz a prévia.
CREATE POLICY p_scope ON io.import_batch
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON io.import_row
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id));
GRANT DELETE ON io.import_row TO logiflow_runtime;
-- ================================================================ PK-08 · M14/M15 (rotas, paradas, roteirizações e romaneios)
-- Depois do bloco PK-04 (que derruba as políticas e revoga os grants do schema ops). Somente administrativo, pela filial
-- da rota; paradas e volumes da parada são reescritos inteiros na edição do rascunho (DELETE + INSERT).
ALTER TABLE ops.route ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.route FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.stop ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.stop FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.stop_volume ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.stop_volume FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.optimization ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.optimization FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.manifest ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.manifest FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.manifest_revision ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.manifest_revision FORCE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS p_scope ON ops.route;
DROP POLICY IF EXISTS p_scope ON ops.stop;
DROP POLICY IF EXISTS p_scope ON ops.stop_volume;
DROP POLICY IF EXISTS p_scope ON ops.optimization;
DROP POLICY IF EXISTS p_scope ON ops.manifest;
DROP POLICY IF EXISTS p_scope ON ops.manifest_revision;
CREATE POLICY p_scope ON ops.route
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON ops.stop
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON ops.stop_volume
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON ops.optimization
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON ops.manifest
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON ops.manifest_revision
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));

GRANT SELECT, INSERT, UPDATE ON ops.route, ops.stop, ops.stop_volume, ops.optimization, ops.manifest, ops.manifest_revision
  TO logiflow_runtime;
GRANT DELETE ON ops.stop, ops.stop_volume TO logiflow_runtime;
-- ================================================================ PK-07 · M12 custódia completa/conciliação e M13 expedição/transferências
-- Tabelas novas do schema ops (as políticas de ops são recriadas pelo laço do bloco PK-04, que roda antes deste).
-- Conciliação e expedição: somente administrativo, pela filial do depósito. Transferência: bilateral (origem ou
-- destino no alcance); o serviço autoriza origem para criar/embarcar/cancelar e destino para receber.
ALTER TABLE ops.reconciliation ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.reconciliation FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.reconciliation_item ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.reconciliation_item FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.dispatch ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.dispatch FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.transfer ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.transfer FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.transfer_volume ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.transfer_volume FORCE ROW LEVEL SECURITY;

CREATE POLICY p_scope ON ops.reconciliation
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON ops.reconciliation_item
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON ops.dispatch
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON ops.transfer
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND (sys.branch_ok(from_branch_id) OR sys.branch_ok(to_branch_id)))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND (sys.branch_ok(from_branch_id) OR sys.branch_ok(to_branch_id)));
CREATE POLICY p_scope ON ops.transfer_volume
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND (sys.branch_ok(from_branch_id) OR sys.branch_ok(to_branch_id)))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND (sys.branch_ok(from_branch_id) OR sys.branch_ok(to_branch_id)));

-- Destino da transferência (TL-13-04): depósitos ativos de filiais ativas da empresa, somente código e nome, sem abrir
-- org.depot/org.branch fora do alcance. Responde apenas no contexto administrativo.
CREATE OR REPLACE FUNCTION ops.fn_transfer_depots()
RETURNS TABLE (depot_id uuid, depot_code text, depot_name text, branch_id uuid, branch_code text, branch_name text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  SELECT d.id, d.code::text, d.name::text, b.id, b.code::text, b.name::text
  FROM org.depot d
  JOIN org.branch b ON b.tenant_id = d.tenant_id AND b.id = d.branch_id
  WHERE sys.ctx_portal() = 'admin' AND d.tenant_id = sys.ctx_tenant() AND d.active AND b.active
  ORDER BY b.name, d.name $$;
REVOKE ALL ON FUNCTION ops.fn_transfer_depots() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION ops.fn_transfer_depots() TO logiflow_runtime;

-- Cabeça do livro de custódia de um volume (última sequência e último evento físico, sem compensações nem movimentos
-- estornados), independente da filial do leitor: a filial de destino de uma transferência continua o mesmo livro sem
-- enxergar os movimentos da origem. Devolve só números; o volume já foi lido e travado sob RLS pelo chamador.
CREATE OR REPLACE FUNCTION ops.fn_volume_ledger_head(p_volume uuid)
RETURNS TABLE (last_sequence bigint, last_physical timestamptz)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  SELECT COALESCE(max(m.sequence), 0)::bigint,
         max(m.occurred_at) FILTER (WHERE m.reverses_id IS NULL AND NOT EXISTS (
           SELECT 1 FROM ops.movement r WHERE r.tenant_id = m.tenant_id AND r.reverses_id = m.id))
  FROM ops.movement m
  WHERE m.tenant_id = sys.ctx_tenant() AND m.volume_id = p_volume $$;
REVOKE ALL ON FUNCTION ops.fn_volume_ledger_head(uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION ops.fn_volume_ledger_head(uuid) TO logiflow_runtime;

GRANT SELECT, INSERT, UPDATE ON ops.reconciliation, ops.reconciliation_item, ops.dispatch, ops.transfer, ops.transfer_volume
  TO logiflow_runtime;
-- ================================================================ PK-09 · M16/M17/M18/M19 (entregas, ocorrências, comprovantes e reversa)
-- Depois do bloco PK-04 (que derruba as políticas e revoga os grants do schema ops). Escopo T/B/C da encomenda: filial
-- comercial no alcance ou manejo ativo de algum volume da encomenda pela filial (RN-10-04, só administrativo); o portal
-- do cliente lê/abre apenas o próprio cliente (publicação e projeção conferidas na aplicação). Prova e anexos da prova
-- são append-only; tentativas e volumes de tentativa só mudam o vínculo vigente (active/proof_id), nunca são apagados.
ALTER TABLE ops.delivery_attempt ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.delivery_attempt FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.attempt_volume ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.attempt_volume FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.incident ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.incident FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.address_correction ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.address_correction FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.proof ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.proof FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.proof_file ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.proof_file FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.reverse_case ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.reverse_case FORCE ROW LEVEL SECURITY;
ALTER TABLE ops.reverse_volume ENABLE ROW LEVEL SECURITY;
ALTER TABLE ops.reverse_volume FORCE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS p_scope ON ops.delivery_attempt;
DROP POLICY IF EXISTS p_scope ON ops.attempt_volume;
DROP POLICY IF EXISTS p_scope ON ops.incident;
DROP POLICY IF EXISTS p_scope ON ops.address_correction;
DROP POLICY IF EXISTS p_scope ON ops.proof;
DROP POLICY IF EXISTS p_scope ON ops.proof_file;
DROP POLICY IF EXISTS p_scope ON ops.reverse_case;
DROP POLICY IF EXISTS p_scope ON ops.reverse_volume;
CREATE POLICY p_scope ON ops.delivery_attempt
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = delivery_attempt.tenant_id AND a.shipment_id = delivery_attempt.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = delivery_attempt.tenant_id AND a.shipment_id = delivery_attempt.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))));
CREATE POLICY p_scope ON ops.attempt_volume
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = attempt_volume.tenant_id AND a.shipment_id = attempt_volume.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = attempt_volume.tenant_id AND a.shipment_id = attempt_volume.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))));
CREATE POLICY p_scope ON ops.incident
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = incident.tenant_id AND a.shipment_id = incident.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = incident.tenant_id AND a.shipment_id = incident.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))));
CREATE POLICY p_scope ON ops.address_correction
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = address_correction.tenant_id AND a.shipment_id = address_correction.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = address_correction.tenant_id AND a.shipment_id = address_correction.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))));
CREATE POLICY p_scope ON ops.proof
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = proof.tenant_id AND a.shipment_id = proof.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = proof.tenant_id AND a.shipment_id = proof.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))));
CREATE POLICY p_scope ON ops.proof_file
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.proof p JOIN ops.volume_branch_access a ON a.tenant_id = p.tenant_id AND a.shipment_id = p.shipment_id
    WHERE p.tenant_id = proof_file.tenant_id AND p.id = proof_file.proof_id AND a.active_handling AND sys.branch_ok(a.branch_id)))))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.proof p JOIN ops.volume_branch_access a ON a.tenant_id = p.tenant_id AND a.shipment_id = p.shipment_id
    WHERE p.tenant_id = proof_file.tenant_id AND p.id = proof_file.proof_id AND a.active_handling AND sys.branch_ok(a.branch_id)))));
CREATE POLICY p_scope ON ops.reverse_case
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = reverse_case.tenant_id AND a.shipment_id = reverse_case.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = reverse_case.tenant_id AND a.shipment_id = reverse_case.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))));
CREATE POLICY p_scope ON ops.reverse_volume
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = reverse_volume.tenant_id AND a.shipment_id = reverse_volume.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND (sys.branch_ok(branch_id) OR (sys.is_admin() AND EXISTS (
    SELECT 1 FROM ops.volume_branch_access a
    WHERE a.tenant_id = reverse_volume.tenant_id AND a.shipment_id = reverse_volume.shipment_id AND a.active_handling AND sys.branch_ok(a.branch_id)))));

GRANT SELECT, INSERT, UPDATE ON ops.delivery_attempt, ops.attempt_volume, ops.incident, ops.address_correction, ops.proof,
  ops.reverse_case, ops.reverse_volume TO logiflow_runtime;
GRANT SELECT, INSERT ON ops.proof_file TO logiflow_runtime;
-- ================================================================ PK-11 · M20 (pausas de SLA, alertas e indicadores)
-- Depois dos blocos PK-03/PK-04 (grants de sla e política de sla.clock). sla.pause herda o escopo T/B/C do relógio
-- (o encerramento do relógio por comando do cliente completa a pausa aberta); a API só expõe pausas no administrativo
-- (indicadores.pause). Pausas não são apagadas: a retomada só fecha o intervalo. A varredura de alertas recebe apenas identificadores mínimos.
ALTER TABLE sla.pause ENABLE ROW LEVEL SECURITY;
ALTER TABLE sla.pause FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS p_scope ON sla.pause;
CREATE POLICY p_scope ON sla.pause
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id));
REVOKE ALL ON sla.pause FROM logiflow_runtime;
GRANT SELECT, INSERT, UPDATE ON sla.pause TO logiflow_runtime;

-- Relógios ativos que atingiram o limiar de risco (ou o prazo) sem alerta publicado para o prazo efetivo corrente.
CREATE OR REPLACE FUNCTION sla.fn_due_alerts(p_limit int, p_now timestamptz)
RETURNS TABLE (id uuid, tenant_id uuid)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  SELECT c.id, c.tenant_id FROM sla.clock c
  WHERE c.status = 'active' AND c.alerted_at IS NULL AND coalesce(c.risk_at, c.effective_due_at) <= p_now
  ORDER BY coalesce(c.risk_at, c.effective_due_at) LIMIT p_limit $$;
REVOKE ALL ON FUNCTION sla.fn_due_alerts(int, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION sla.fn_due_alerts(int, timestamptz) TO logiflow_runtime;

-- ================================================================ PK-10 · M21 faturamento/recebimentos e M22 comissões/acertos
-- Encargos, itens, comissões, políticas e acertos: somente administrativo, pela filial (política de comissão sem
-- filial é de nível empresa). Fatura e livro: o portal do cliente lê só o próprio cliente, nunca rascunho nem proposta
-- pendente/recusada (RN-21-03); escrita somente administrativa (o job de PDF roda no contexto system).
ALTER TABLE billing.charge ENABLE ROW LEVEL SECURITY;
ALTER TABLE billing.charge FORCE ROW LEVEL SECURITY;
ALTER TABLE billing.invoice ENABLE ROW LEVEL SECURITY;
ALTER TABLE billing.invoice FORCE ROW LEVEL SECURITY;
ALTER TABLE billing.invoice_item ENABLE ROW LEVEL SECURITY;
ALTER TABLE billing.invoice_item FORCE ROW LEVEL SECURITY;
ALTER TABLE billing.ledger ENABLE ROW LEVEL SECURITY;
ALTER TABLE billing.ledger FORCE ROW LEVEL SECURITY;
ALTER TABLE billing.commission_policy ENABLE ROW LEVEL SECURITY;
ALTER TABLE billing.commission_policy FORCE ROW LEVEL SECURITY;
ALTER TABLE billing.commission ENABLE ROW LEVEL SECURITY;
ALTER TABLE billing.commission FORCE ROW LEVEL SECURITY;
ALTER TABLE billing.settlement ENABLE ROW LEVEL SECURITY;
ALTER TABLE billing.settlement FORCE ROW LEVEL SECURITY;
ALTER TABLE billing.settlement_item ENABLE ROW LEVEL SECURITY;
ALTER TABLE billing.settlement_item FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS p_scope ON billing.charge;
DROP POLICY IF EXISTS p_scope ON billing.invoice;
DROP POLICY IF EXISTS p_scope ON billing.invoice_item;
DROP POLICY IF EXISTS p_scope ON billing.ledger;
DROP POLICY IF EXISTS p_scope ON billing.commission_policy;
DROP POLICY IF EXISTS p_scope ON billing.commission;
DROP POLICY IF EXISTS p_scope ON billing.settlement;
DROP POLICY IF EXISTS p_scope ON billing.settlement_item;

CREATE POLICY p_scope ON billing.charge
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON billing.invoice
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id)
         AND (sys.is_admin() OR (status <> 'draft' AND number IS NOT NULL)))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON billing.invoice_item
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON billing.ledger
  USING (tenant_id = sys.ctx_tenant() AND sys.client_ok(client_id) AND sys.branch_ok(branch_id)
         AND (sys.is_admin() OR status = 'approved'))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON billing.commission_policy
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON billing.commission
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON billing.settlement
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));
CREATE POLICY p_scope ON billing.settlement_item
  USING (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id))
  WITH CHECK (tenant_id = sys.ctx_tenant() AND sys.is_admin() AND sys.branch_ok(branch_id));

REVOKE ALL ON billing.charge, billing.invoice, billing.invoice_item, billing.ledger, billing.commission_policy, billing.commission,
  billing.settlement, billing.settlement_item FROM logiflow_runtime;
-- Livro imutável por convenção do serviço: proposta decidida uma vez; sem DELETE.
GRANT SELECT, INSERT, UPDATE ON billing.charge, billing.invoice, billing.ledger, billing.commission_policy, billing.settlement TO logiflow_runtime;
-- Itens de rascunho são retirados (edição/descarte); pendência de comissão sem política é refeita quando a política existe.
GRANT SELECT, INSERT, DELETE ON billing.invoice_item, billing.settlement_item TO logiflow_runtime;
GRANT SELECT, INSERT, UPDATE, DELETE ON billing.commission TO logiflow_runtime;

-- ================================================================ PK-12 (fechamento) · agendamento da retenção (RNF-16, D04)
-- A rotina diária roda com o papel de runtime (sem DDL, sem alterar a trilha) no escopo de sistema de cada tenant. Esta
-- rotina estreita devolve só os IDs das empresas ativas ainda sem execução agendada no modo pedido desde p_since (marca
-- privacidade.retencao.execucao na trilha): é a idempotência diária, sem dar leitura da trilha ao runtime.
CREATE OR REPLACE FUNCTION audit.fn_retention_pending(p_since timestamptz, p_dry_run boolean)
RETURNS TABLE (tenant_id uuid)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
  SELECT t.id FROM org.tenant t
  WHERE t.active AND NOT EXISTS (
    SELECT 1 FROM audit.entry e
    WHERE e.tenant_id = t.id AND e.action = 'privacidade.retencao.execucao' AND e.occurred_at >= p_since
      AND e.changes @> jsonb_build_array(jsonb_build_object('field', 'dryRun', 'after', CASE WHEN p_dry_run THEN 'true' ELSE 'false' END)))
  ORDER BY t.id $$;
REVOKE ALL ON FUNCTION audit.fn_retention_pending(timestamptz, boolean) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION audit.fn_retention_pending(timestamptz, boolean) TO logiflow_runtime;
