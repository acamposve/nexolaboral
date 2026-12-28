import { useEffect, useState } from "react";

import {
  ApiError,
  getApps,
  getAuditChanges,
  getHealth,
  getTenantFeatures,
  getTenants,
  getVersion,
  setKillSwitch,
  setTenantEntitlement,
  setTenantFeatureFlag,
  upsertTenantApp,
} from "./api";
import {
  describeReason,
  describeSource,
  formatTimestamp,
  formatWindow,
  onOff,
} from "./lib/format";
import type {
  AdminApp,
  AdminAuditChange,
  AdminTenant,
  AdminTenantFeature,
  AdminTenantFeatures,
  HealthResponse,
  VersionResponse,
} from "./types";

function errorMessage(error: unknown): string {
  if (error instanceof ApiError) {
    if (error.status === 401) {
      return "Token ausente o inválido.";
    }

    if (error.status === 403) {
      return "El token no tiene el scope necesario para esta operación.";
    }

    if (error.status === 409 && error.code === "idempotency_key_conflict") {
      return "La Idempotency-Key ya fue usada con una solicitud distinta. Reintentá con una clave nueva.";
    }

    if (error.status === 503) {
      return "La API o la base de plataforma no están disponibles.";
    }

    return error.message;
  }

  return error instanceof Error ? error.message : "Error inesperado.";
}

function formatState(value: unknown): string {
  if (value === null || value === undefined) {
    return "—";
  }

  return JSON.stringify(value, null, 2);
}

function App() {
  const [health, setHealth] = useState<HealthResponse | null>(null);
  const [version, setVersion] = useState<VersionResponse | null>(null);
  const [token, setToken] = useState("");
  const [tenants, setTenants] = useState<AdminTenant[]>([]);
  const [apps, setApps] = useState<AdminApp[]>([]);
  const [selectedTenantId, setSelectedTenantId] = useState<string | null>(null);
  const [features, setFeatures] = useState<AdminTenantFeatures | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [reason, setReason] = useState("");
  const [mappingTenantId, setMappingTenantId] = useState("");
  const [mappingAppKey, setMappingAppKey] = useState("");
  const [mappingExternalRef, setMappingExternalRef] = useState("");
  const [mappingStatus, setMappingStatus] = useState("active");
  const [auditTenantId, setAuditTenantId] = useState("");
  const [auditCorrelationId, setAuditCorrelationId] = useState("");
  const [auditFrom, setAuditFrom] = useState("");
  const [auditTo, setAuditTo] = useState("");
  const [auditChanges, setAuditChanges] = useState<AdminAuditChange[]>([]);
  const [auditLoading, setAuditLoading] = useState(false);

  useEffect(() => {
    let cancelled = false;

    void Promise.all([getHealth(), getVersion()])
      .then(([healthResult, versionResult]) => {
        if (cancelled) {
          return;
        }

        setHealth(healthResult.data);
        setVersion(versionResult.data);
      })
      .catch((requestError: unknown) => {
        if (!cancelled) {
          setError(errorMessage(requestError));
        }
      });

    return () => {
      cancelled = true;
    };
  }, []);

  function applyMappingSelection(
    tenantId: string,
    appKey: string,
    sourceTenants: AdminTenant[],
  ): void {
    setMappingTenantId(tenantId);
    setMappingAppKey(appKey);
    const mapping = sourceTenants
      .find((tenant) => tenant.id === tenantId)
      ?.apps.find((app) => app.appKey === appKey);
    setMappingExternalRef(mapping?.externalTenantRef ?? "");
    setMappingStatus(mapping?.status ?? "active");
  }

  async function refreshAdmin(): Promise<void> {
    const trimmed = token.trim();
    if (!trimmed) {
      return;
    }

    const [tenantsResult, appsResult] = await Promise.all([
      getTenants(trimmed),
      getApps(trimmed),
    ]);
    setTenants(tenantsResult.data);
    setApps(appsResult.data);

    const nextTenant =
      tenantsResult.data.find((tenant) => tenant.id === selectedTenantId) ??
      tenantsResult.data[0];
    if (nextTenant) {
      setSelectedTenantId(nextTenant.id);
      const featuresResult = await getTenantFeatures(nextTenant.id, trimmed);
      setFeatures(featuresResult.data);
    } else {
      setSelectedTenantId(null);
      setFeatures(null);
    }
  }

  async function loadAdmin(): Promise<void> {
    const trimmed = token.trim();
    if (!trimmed) {
      setError("Pegá un operator token para cargar la administración.");
      return;
    }

    setLoading(true);
    setError(null);
    setNotice(null);

    try {
      const [tenantsResult, appsResult] = await Promise.all([
        getTenants(trimmed),
        getApps(trimmed),
      ]);
      setTenants(tenantsResult.data);
      setApps(appsResult.data);

      const nextTenant =
        tenantsResult.data.find((tenant) => tenant.id === selectedTenantId) ??
        tenantsResult.data[0];
      if (nextTenant) {
        setSelectedTenantId(nextTenant.id);
        const featuresResult = await getTenantFeatures(nextTenant.id, trimmed);
        setFeatures(featuresResult.data);
      } else {
        setSelectedTenantId(null);
        setFeatures(null);
      }

      const nextMappingTenant =
        tenantsResult.data.find((tenant) => tenant.id === mappingTenantId) ?? nextTenant;
      const nextMappingApp =
        appsResult.data.find((app) => app.key === mappingAppKey) ?? appsResult.data[0];
      if (nextMappingTenant && nextMappingApp) {
        applyMappingSelection(nextMappingTenant.id, nextMappingApp.key, tenantsResult.data);
      } else {
        setMappingTenantId(nextMappingTenant?.id ?? "");
        setMappingAppKey(nextMappingApp?.key ?? "");
        setMappingExternalRef("");
        setMappingStatus("active");
      }
    } catch (requestError: unknown) {
      setError(errorMessage(requestError));
    } finally {
      setLoading(false);
    }
  }

  async function selectTenant(tenantId: string): Promise<void> {
    const trimmed = token.trim();
    if (!trimmed) {
      return;
    }

    setSelectedTenantId(tenantId);
    setLoading(true);
    setError(null);
    setNotice(null);

    try {
      const result = await getTenantFeatures(tenantId, trimmed);
      setFeatures(result.data);
    } catch (requestError: unknown) {
      setError(errorMessage(requestError));
    } finally {
      setLoading(false);
    }
  }

  function requireChangeReason(): string | null {
    const value = reason.trim();
    if (!value) {
      setError("El motivo es obligatorio para cambios de concesión, flag o kill switch.");
      return null;
    }

    return value;
  }

  async function toggleEntitlement(feature: AdminTenantFeature): Promise<void> {
    if (!selectedTenantId) {
      return;
    }

    const trimmed = token.trim();
    if (!trimmed) {
      setError("Pegá un operator token para cambiar una concesión.");
      return;
    }

    const changeReason = requireChangeReason();
    if (!changeReason) {
      return;
    }

    const nextStatus = feature.tenantEntitlementStatus === "active" ? "suspended" : "active";
    setLoading(true);
    setError(null);
    setNotice(null);

    try {
      const result = await setTenantEntitlement(
        selectedTenantId,
        feature.featureKey,
        nextStatus,
        trimmed,
        changeReason,
      );
      await refreshAdmin();
      setNotice(
        `Concesión ${nextStatus} para ${feature.featureKey}. Correlación: ${result.correlationId ?? "—"}.`,
      );
    } catch (requestError: unknown) {
      setError(errorMessage(requestError));
    } finally {
      setLoading(false);
    }
  }

  async function toggleFeatureFlag(feature: AdminTenantFeature): Promise<void> {
    if (!selectedTenantId) {
      return;
    }

    const trimmed = token.trim();
    if (!trimmed) {
      setError("Pegá un operator token para cambiar un flag.");
      return;
    }

    const changeReason = requireChangeReason();
    if (!changeReason) {
      return;
    }

    const currentFlag = feature.tenantFlagEnabled ?? feature.defaultEnabled;
    const next = !currentFlag;
    setLoading(true);
    setError(null);
    setNotice(null);

    try {
      const result = await setTenantFeatureFlag(
        selectedTenantId,
        feature.featureKey,
        next,
        trimmed,
        changeReason,
      );
      await refreshAdmin();
      setNotice(
        `Override ${onOff(next)} para ${feature.featureKey}. Correlación: ${result.correlationId ?? "—"}.`,
      );
    } catch (requestError: unknown) {
      setError(errorMessage(requestError));
    } finally {
      setLoading(false);
    }
  }

  async function toggleKillSwitch(feature: AdminTenantFeature): Promise<void> {
    const trimmed = token.trim();
    if (!trimmed) {
      setError("Pegá un operator token para cambiar un kill switch.");
      return;
    }

    const changeReason = requireChangeReason();
    if (!changeReason) {
      return;
    }

    const nextEnabled = !feature.killSwitchKeys.includes(feature.featureKey);
    setLoading(true);
    setError(null);
    setNotice(null);

    try {
      const result = await setKillSwitch(feature.featureKey, nextEnabled, trimmed, changeReason);
      await refreshAdmin();
      setNotice(
        `Kill switch ${onOff(nextEnabled)} para ${feature.featureKey}. Correlación: ${result.correlationId ?? "—"}.`,
      );
    } catch (requestError: unknown) {
      setError(errorMessage(requestError));
    } finally {
      setLoading(false);
    }
  }

  async function saveMapping(): Promise<void> {
    const trimmed = token.trim();
    if (!trimmed) {
      setError("Pegá un operator token para guardar un mapeo.");
      return;
    }

    if (!mappingTenantId || !mappingAppKey) {
      setError("Seleccioná un tenant y una app para guardar el mapeo.");
      return;
    }

    const externalRef = mappingExternalRef.trim();
    if (!externalRef) {
      setError("El external tenant ref es obligatorio.");
      return;
    }

    setLoading(true);
    setError(null);
    setNotice(null);

    try {
      const result = await upsertTenantApp(
        mappingTenantId,
        mappingAppKey,
        externalRef,
        mappingStatus,
        trimmed,
      );
      await refreshAdmin();
      setMappingExternalRef(result.data.externalTenantRef);
      setMappingStatus(result.data.status);
      setNotice(
        `Mapeo ${result.data.appKey} guardado para ${result.data.externalTenantRef}. Correlación: ${result.correlationId ?? "—"}.`,
      );
    } catch (requestError: unknown) {
      setError(errorMessage(requestError));
    } finally {
      setLoading(false);
    }
  }

  async function loadAudit(): Promise<void> {
    const trimmed = token.trim();
    if (!trimmed) {
      setError("Pegá un operator token con scope platform.audit.read para consultar la auditoría.");
      return;
    }

    if (auditFrom && auditTo && new Date(auditFrom) >= new Date(auditTo)) {
      setError("La vigencia desde debe ser anterior a la vigencia hasta.");
      return;
    }

    setAuditLoading(true);
    setError(null);
    setNotice(null);

    try {
      const result = await getAuditChanges(
        {
          tenantId: auditTenantId || undefined,
          correlationId: auditCorrelationId.trim() || undefined,
          occurredAfter: auditFrom ? new Date(auditFrom).toISOString() : undefined,
          occurredBefore: auditTo ? new Date(auditTo).toISOString() : undefined,
          limit: 200,
        },
        trimmed,
      );
      setAuditChanges(result.data);
      setNotice(
        `Auditoría consultada: ${result.data.length} cambios. Correlación: ${result.correlationId ?? "—"}.`,
      );
    } catch (requestError: unknown) {
      setError(errorMessage(requestError));
    } finally {
      setAuditLoading(false);
    }
  }

  return (
    <>
      <header className="topbar">
        <div>
          <p className="eyebrow">NexoLaboral Platform</p>
          <h1>Shell de administración</h1>
        </div>
        <div className="status-panel">
          <span className={`status-dot ${health?.status === "ok" ? "ok" : "down"}`} />
          <span>
            API: {health?.service ?? "..."} · {health?.status ?? "sin respuesta"}
          </span>
          {version ? (
            <span>
              v{version.version} · {version.commit} · {version.environment}
            </span>
          ) : null}
        </div>
      </header>

      <main>
        <section className="panel">
          <h2>Acceso de operador</h2>
          <p className="hint">
            Token temporal F0.2. Se mantiene sólo en la memoria de esta pestaña; no se guarda en
            localStorage. Para administración usá <code>platform.admin</code>; para la vista de
            auditoría, además, <code>platform.audit.read</code>. El objetivo es OIDC propio
            (ADR-001).
          </p>
          <label htmlFor="operator-token">Operator token</label>
          <input
            id="operator-token"
            type="password"
            value={token}
            autoComplete="off"
            spellCheck={false}
            onChange={(event) => setToken(event.target.value)}
            placeholder="op1..."
          />
          <div className="actions">
            <button type="button" onClick={() => void loadAdmin()} disabled={loading}>
              {loading ? "Cargando..." : "Cargar administración"}
            </button>
          </div>
        </section>

        {error ? (
          <div className="banner error" role="alert">
            {error}
          </div>
        ) : null}
        {notice ? (
          <div className="banner notice" role="status">
            {notice}
          </div>
        ) : null}

        <section className="panel">
          <h2>Apps registradas</h2>
          {apps.length === 0 ? (
            <p className="muted">Cargá la administración con un token para ver las apps.</p>
          ) : (
            <table>
              <caption>Apps registradas en el control plane</caption>
              <thead>
                <tr>
                  <th scope="col">Key</th>
                  <th scope="col">Nombre</th>
                  <th scope="col">Estado</th>
                </tr>
              </thead>
              <tbody>
                {apps.map((app) => (
                  <tr key={app.id}>
                    <td>
                      <code>{app.key}</code>
                    </td>
                    <td>{app.name}</td>
                    <td>{app.status}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>

        <section className="panel">
          <h2>Tenants</h2>
          {tenants.length === 0 ? (
            <p className="muted">No hay tenants cargados.</p>
          ) : (
            <table>
              <caption>Tenants y mapeo de apps</caption>
              <thead>
                <tr>
                  <th scope="col">Nombre</th>
                  <th scope="col">Estado</th>
                  <th scope="col">Plan</th>
                  <th scope="col">Apps</th>
                  <th scope="col">Acción</th>
                </tr>
              </thead>
              <tbody>
                {tenants.map((tenant) => (
                  <tr
                    key={tenant.id}
                    className={tenant.id === selectedTenantId ? "selected" : undefined}
                  >
                    <td>{tenant.name}</td>
                    <td>{tenant.status}</td>
                    <td>{tenant.planCode ?? "—"}</td>
                    <td>
                      {tenant.apps.length === 0
                        ? "—"
                        : tenant.apps
                            .map(
                              (app) =>
                                `${app.appKey} (${app.externalTenantRef}, ${app.status})`,
                            )
                            .join(" · ")}
                    </td>
                    <td>
                      <button
                        type="button"
                        onClick={() => void selectTenant(tenant.id)}
                        disabled={loading}
                      >
                        Ver toggles
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>

        <section className="panel">
          <h2>Mapeo tenant ↔ app</h2>
          <p className="hint">
            Crea o actualiza el mapeo <code>tenant_apps</code>. El mapeo no lleva motivo; el API
            registra actor y correlación en la auditoría.
          </p>
          <div className="form-grid">
            <div>
              <label htmlFor="mapping-tenant">Tenant</label>
              <select
                id="mapping-tenant"
                value={mappingTenantId}
                onChange={(event) => {
                  const tenantId = event.target.value;
                  const appKey = mappingAppKey || apps[0]?.key || "";
                  applyMappingSelection(tenantId, appKey, tenants);
                }}
              >
                <option value="">Seleccionar tenant</option>
                {tenants.map((tenant) => (
                  <option key={tenant.id} value={tenant.id}>
                    {tenant.name}
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label htmlFor="mapping-app">App</label>
              <select
                id="mapping-app"
                value={mappingAppKey}
                onChange={(event) => {
                  applyMappingSelection(mappingTenantId, event.target.value, tenants);
                }}
              >
                <option value="">Seleccionar app</option>
                {apps.map((app) => (
                  <option key={app.id} value={app.key}>
                    {app.name} ({app.key})
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label htmlFor="mapping-ref">External tenant ref</label>
              <input
                id="mapping-ref"
                value={mappingExternalRef}
                maxLength={500}
                onChange={(event) => setMappingExternalRef(event.target.value)}
              />
            </div>
            <div>
              <label htmlFor="mapping-status">Estado</label>
              <select
                id="mapping-status"
                value={mappingStatus}
                onChange={(event) => setMappingStatus(event.target.value)}
              >
                <option value="active">active</option>
                <option value="suspended">suspended</option>
                <option value="retired">retired</option>
              </select>
            </div>
          </div>
          <div className="actions">
            <button
              type="button"
              onClick={() => void saveMapping()}
              disabled={loading || !mappingTenantId || !mappingAppKey}
            >
              Guardar mapeo
            </button>
          </div>
        </section>

        {features ? (
          <section className="panel">
            <div className="panel-head">
              <div>
                <h2>{features.tenantName}</h2>
                <p className="muted">
                  Tenant {features.tenantStatus} · plan {features.planCode ?? "—"}
                </p>
              </div>
            </div>

            <label htmlFor="change-reason">Motivo del cambio (obligatorio)</label>
            <input
              id="change-reason"
              value={reason}
              maxLength={500}
              onChange={(event) => setReason(event.target.value)}
              placeholder="Ej.: habilitar facturación para el tenant"
            />
            <p className="hint">
              El motivo se aplica a los toggles de concesión, flag y kill switch de esta sección.
            </p>

            {features.features.length === 0 ? (
              <p className="muted">No hay features para apps activas de este tenant.</p>
            ) : (
              <div className="feature-list">
                {features.features.map((feature) => {
                  const currentFlag = feature.tenantFlagEnabled ?? feature.defaultEnabled;
                  const nextFlag = !currentFlag;
                  const flagLabel =
                    feature.tenantFlagEnabled === null
                      ? `Forzar ${onOff(nextFlag)}`
                      : `Cambiar override a ${onOff(nextFlag)}`;
                  const entitlementActive = feature.tenantEntitlementStatus === "active";
                  const killSwitchEnabled = feature.killSwitchKeys.includes(feature.featureKey);

                  return (
                    <article className="feature" key={feature.featureKey}>
                      <div className="feature-head">
                        <div>
                          <h3>{feature.featureName}</h3>
                          <code>{feature.featureKey}</code>
                          <span className="muted">
                            {" "}
                            · {feature.appName} ({feature.appKey})
                          </span>
                        </div>
                        <span className={feature.allowed ? "badge ok" : "badge blocked"}>
                          {feature.allowed ? "Permitido" : "Bloqueado"}
                        </span>
                      </div>

                      <p className="reason">
                        <strong>{describeReason(feature.reason)}</strong> · fuente:{" "}
                        {describeSource(feature.source)}
                      </p>

                      <dl className="facts">
                        <div>
                          <dt>Default</dt>
                          <dd>{onOff(feature.defaultEnabled)}</dd>
                        </div>
                        <div>
                          <dt>Plan</dt>
                          <dd>{feature.planEntitled ? "Incluida" : "No incluida"}</dd>
                        </div>
                        <div>
                          <dt>Concesión tenant</dt>
                          <dd>
                            {feature.tenantEntitlementStatus ?? "—"}
                            <br />
                            <small>
                              {formatWindow(
                                feature.tenantEntitlementEffectiveFrom,
                                feature.tenantEntitlementExpiresAt,
                              )}
                            </small>
                          </dd>
                        </div>
                        <div>
                          <dt>Override flag</dt>
                          <dd>
                            {feature.tenantFlagEnabled === null
                              ? "Sin override"
                              : onOff(feature.tenantFlagEnabled)}
                            <br />
                            <small>
                              {formatWindow(
                                feature.tenantFlagEffectiveFrom,
                                feature.tenantFlagExpiresAt,
                              )}
                            </small>
                          </dd>
                        </div>
                        <div>
                          <dt>Kill switch</dt>
                          <dd>
                            {feature.killSwitchKeys.length > 0
                              ? feature.killSwitchKeys.join(", ")
                              : "—"}
                          </dd>
                        </div>
                      </dl>

                      <div className="feature-actions">
                        <button
                          type="button"
                          onClick={() => void toggleEntitlement(feature)}
                          disabled={loading || !reason.trim()}
                        >
                          {entitlementActive ? "Suspender concesión" : "Activar concesión"}
                        </button>
                        <button
                          type="button"
                          onClick={() => void toggleFeatureFlag(feature)}
                          disabled={loading || !reason.trim()}
                        >
                          {flagLabel}
                        </button>
                        <button
                          type="button"
                          onClick={() => void toggleKillSwitch(feature)}
                          disabled={loading || !reason.trim()}
                        >
                          {killSwitchEnabled
                            ? "Desactivar kill switch de la feature"
                            : "Activar kill switch de la feature"}
                        </button>
                      </div>
                    </article>
                  );
                })}
              </div>
            )}
          </section>
        ) : null}

        <section className="panel">
          <h2>Auditoría</h2>
          <p className="hint">
            Consulta el log append-only por tenant, correlación y vigencia del registro. Requiere
            un token con <code>platform.audit.read</code>.
          </p>
          <div className="form-grid">
            <div>
              <label htmlFor="audit-tenant">Tenant</label>
              <select
                id="audit-tenant"
                value={auditTenantId}
                onChange={(event) => setAuditTenantId(event.target.value)}
              >
                <option value="">Todos los tenants</option>
                {tenants.map((tenant) => (
                  <option key={tenant.id} value={tenant.id}>
                    {tenant.name}
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label htmlFor="audit-correlation">Correlación</label>
              <input
                id="audit-correlation"
                value={auditCorrelationId}
                maxLength={128}
                onChange={(event) => setAuditCorrelationId(event.target.value)}
              />
            </div>
            <div>
              <label htmlFor="audit-from">Vigencia desde (hora local)</label>
              <input
                id="audit-from"
                type="datetime-local"
                value={auditFrom}
                onChange={(event) => setAuditFrom(event.target.value)}
              />
            </div>
            <div>
              <label htmlFor="audit-to">Vigencia hasta (hora local)</label>
              <input
                id="audit-to"
                type="datetime-local"
                value={auditTo}
                onChange={(event) => setAuditTo(event.target.value)}
              />
            </div>
          </div>
          <div className="actions">
            <button
              type="button"
              onClick={() => void loadAudit()}
              disabled={auditLoading || !token.trim()}
            >
              {auditLoading ? "Buscando..." : "Buscar auditoría"}
            </button>
          </div>

          {auditChanges.length === 0 ? (
            <p className="muted">No hay cambios para los filtros seleccionados.</p>
          ) : (
            <div className="audit-table-wrap">
              <table className="audit-table">
                <caption>Cambios auditados (más recientes primero)</caption>
                <thead>
                  <tr>
                    <th scope="col">Fecha</th>
                    <th scope="col">Actor</th>
                    <th scope="col">Tenant</th>
                    <th scope="col">App</th>
                    <th scope="col">Capacidad</th>
                    <th scope="col">Cambio</th>
                    <th scope="col">Motivo</th>
                    <th scope="col">Correlación</th>
                    <th scope="col">Estados</th>
                  </tr>
                </thead>
                <tbody>
                  {auditChanges.map((change) => (
                    <tr key={change.id}>
                      <td>{formatTimestamp(change.occurredAt)}</td>
                      <td>{change.actorSubject ?? "—"}</td>
                      <td>{change.tenantName ?? change.tenantId ?? "—"}</td>
                      <td>{change.appKey ?? "—"}</td>
                      <td>
                        <code>{change.capabilityKey ?? "—"}</code>
                      </td>
                      <td>
                        <code>{change.changeType}</code>
                      </td>
                      <td>{change.reason ?? "—"}</td>
                      <td>
                        <code>{change.correlationId ?? "—"}</code>
                      </td>
                      <td>
                        <details>
                          <summary>Antes / después</summary>
                          <pre>{formatState(change.beforeState)}</pre>
                          <pre>{formatState(change.afterState)}</pre>
                        </details>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>
      </main>
    </>
  );
}

export default App;
