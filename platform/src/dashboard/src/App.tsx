import { useEffect, useState } from "react";

import {
  ApiError,
  getApps,
  getHealth,
  getTenantFeatures,
  getTenants,
  getVersion,
  setTenantFlag,
} from "./api";
import { describeReason, describeSource, formatWindow, onOff } from "./lib/format";
import type {
  AdminApp,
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

    if (error.status === 503) {
      return "La API o la base de plataforma no están disponibles.";
    }

    return error.message;
  }

  return error instanceof Error ? error.message : "Error inesperado.";
}

function App() {
  const [health, setHealth] = useState<HealthResponse | null>(null);
  const [version, setVersion] = useState<VersionResponse | null>(null);
  const [token, setToken] = useState("");
  const [reason, setReason] = useState("Dashboard admin");
  const [tenants, setTenants] = useState<AdminTenant[]>([]);
  const [apps, setApps] = useState<AdminApp[]>([]);
  const [selectedTenantId, setSelectedTenantId] = useState<string | null>(null);
  const [features, setFeatures] = useState<AdminTenantFeatures | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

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

  async function toggleFeature(feature: AdminTenantFeature): Promise<void> {
    if (!selectedTenantId) {
      return;
    }

    const trimmed = token.trim();
    if (!trimmed) {
      setError("Pegá un operator token para cambiar un flag.");
      return;
    }

    const currentFlag = feature.tenantFlagEnabled ?? feature.defaultEnabled;
    const next = !currentFlag;
    setLoading(true);
    setError(null);
    setNotice(null);

    try {
      const result = await setTenantFlag(
        selectedTenantId,
        feature.featureKey,
        next,
        trimmed,
        reason.trim() || "Dashboard override",
      );
      const refreshed = await getTenantFeatures(selectedTenantId, trimmed);
      setFeatures(refreshed.data);
      setNotice(
        `Override ${onOff(next)} para ${feature.featureKey}. Correlación: ${result.correlationId ?? "—"}.`,
      );
    } catch (requestError: unknown) {
      setError(errorMessage(requestError));
    } finally {
      setLoading(false);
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
            Token temporal F0.1. Se mantiene sólo en la memoria de esta pestaña; no se guarda en
            localStorage. El objetivo es OIDC propio (ADR-001).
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

            <label htmlFor="change-reason">Motivo del cambio</label>
            <input
              id="change-reason"
              value={reason}
              maxLength={500}
              onChange={(event) => setReason(event.target.value)}
            />

            {features.features.length === 0 ? (
              <p className="muted">No hay features para apps activas de este tenant.</p>
            ) : (
              <div className="feature-list">
                {features.features.map((feature) => {
                  const currentFlag = feature.tenantFlagEnabled ?? feature.defaultEnabled;
                  const next = !currentFlag;
                  const label =
                    feature.tenantFlagEnabled === null
                      ? `Forzar ${onOff(next)}`
                      : `Cambiar override a ${onOff(next)}`;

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

                      <button
                        type="button"
                        onClick={() => void toggleFeature(feature)}
                        disabled={loading}
                      >
                        {label}
                      </button>
                    </article>
                  );
                })}
              </div>
            )}
          </section>
        ) : null}
      </main>
    </>
  );
}

export default App;
