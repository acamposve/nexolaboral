import { buildAuditQuery } from "./lib/audit";
import type {
  AdminApp,
  AdminAuditChange,
  AdminFeatureDefinition,
  AdminPlan,
  AdminTenant,
  AdminTenantApp,
  AdminTenantFeatures,
  ApiResult,
  AuditFilters,
  HealthResponse,
  VersionResponse,
} from "./types";

export class ApiError extends Error {
  readonly status: number;
  readonly code: string | null;

  constructor(status: number, code: string | null, message: string) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.code = code;
  }
}

function newRandomId(prefix: string): string {
  if (typeof crypto !== "undefined" && typeof crypto.randomUUID === "function") {
    return crypto.randomUUID();
  }

  // HTTP stage hosts are not secure contexts; these ids are trace/idempotency locators, not secrets.
  return `${prefix}-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
}

function newIdempotencyKey(): string {
  return newRandomId("idem");
}

interface RequestOptions {
  token?: string;
  method?: "GET" | "POST" | "PUT" | "PATCH";
  body?: unknown;
  idempotencyKey?: string;
}

async function request<T>(path: string, options: RequestOptions = {}): Promise<ApiResult<T>> {
  const correlationId = newRandomId("web");
  const headers = new Headers({
    Accept: "application/json",
    "X-Correlation-ID": correlationId,
  });

  if (options.token) {
    headers.set("Authorization", `Bearer ${options.token}`);
  }

  if (options.idempotencyKey) {
    headers.set("Idempotency-Key", options.idempotencyKey);
  }

  if (options.body !== undefined) {
    headers.set("Content-Type", "application/json");
  }

  const response = await fetch(path, {
    method: options.method ?? "GET",
    headers,
    body: options.body === undefined ? undefined : JSON.stringify(options.body),
  });

  const responseCorrelationId = response.headers.get("X-Correlation-ID");
  const replayed = response.headers.get("Idempotency-Replayed") === "true";

  if (!response.ok) {
    let code: string | null = null;
    let detail = `HTTP ${response.status}`;

    try {
      const problem = (await response.json()) as {
        code?: string;
        detail?: string;
        title?: string;
      };
      code = problem.code ?? null;
      detail = problem.detail ?? problem.title ?? detail;
    } catch {
      // The 401 challenge has an empty body; the status message is enough.
    }

    throw new ApiError(response.status, code, detail);
  }

  const data = (await response.json()) as T;
  return { data, correlationId: responseCorrelationId, replayed };
}

export function getHealth(): Promise<ApiResult<HealthResponse>> {
  return request<HealthResponse>("/health");
}

export function getVersion(): Promise<ApiResult<VersionResponse>> {
  return request<VersionResponse>("/version");
}

export function getTenants(token: string): Promise<ApiResult<AdminTenant[]>> {
  return request<AdminTenant[]>("/v1/admin/tenants", { token });
}

export function getApps(token: string): Promise<ApiResult<AdminApp[]>> {
  return request<AdminApp[]>("/v1/admin/apps", { token });
}

export function getTenantFeatures(
  tenantId: string,
  token: string,
): Promise<ApiResult<AdminTenantFeatures>> {
  return request<AdminTenantFeatures>(`/v1/admin/tenants/${tenantId}/features`, { token });
}

export function upsertTenantApp(
  tenantId: string,
  appKey: string,
  externalTenantRef: string,
  status: string,
  token: string,
): Promise<ApiResult<AdminTenantApp>> {
  return request<AdminTenantApp>(
    `/v1/admin/tenants/${tenantId}/apps/${encodeURIComponent(appKey)}`,
    {
      token,
      method: "PUT",
      idempotencyKey: newIdempotencyKey(),
      body: { externalTenantRef, status },
    },
  );
}

export function setTenantEntitlement(
  tenantId: string,
  capabilityKey: string,
  status: string,
  token: string,
  reason: string,
): Promise<ApiResult<unknown>> {
  return request<unknown>(
    `/v1/admin/tenants/${tenantId}/entitlements/${encodeURIComponent(capabilityKey)}`,
    {
      token,
      method: "PUT",
      idempotencyKey: newIdempotencyKey(),
      body: { status, reason },
    },
  );
}

export function setTenantFeatureFlag(
  tenantId: string,
  featureKey: string,
  enabled: boolean,
  token: string,
  reason: string,
): Promise<ApiResult<unknown>> {
  return request<unknown>(
    `/v1/admin/tenants/${tenantId}/flags/${encodeURIComponent(featureKey)}`,
    {
      token,
      method: "PUT",
      idempotencyKey: newIdempotencyKey(),
      body: { enabled, reason },
    },
  );
}

export function setKillSwitch(
  key: string,
  enabled: boolean,
  token: string,
  reason: string,
): Promise<ApiResult<unknown>> {
  return request<unknown>(`/v1/admin/kill-switches/${encodeURIComponent(key)}`, {
    token,
    method: "PUT",
    idempotencyKey: newIdempotencyKey(),
    body: { enabled, reason },
  });
}

export function getAuditChanges(
  filters: AuditFilters,
  token: string,
): Promise<ApiResult<AdminAuditChange[]>> {
  return request<AdminAuditChange[]>(`/v1/admin/changes${buildAuditQuery(filters)}`, { token });
}

export function createTenant(
  name: string,
  planCode: string | null,
  status: string,
  token: string,
): Promise<ApiResult<AdminTenant>> {
  return request<AdminTenant>("/v1/admin/tenants", {
    token,
    method: "POST",
    idempotencyKey: newIdempotencyKey(),
    body: { name, planCode, status },
  });
}

export function updateTenant(
  tenantId: string,
  name: string | null,
  planCode: string | null,
  status: string,
  token: string,
): Promise<ApiResult<AdminTenant>> {
  return request<AdminTenant>(`/v1/admin/tenants/${tenantId}`, {
    token,
    method: "PATCH",
    idempotencyKey: newIdempotencyKey(),
    body: { name, planCode, status },
  });
}

export function upsertPlan(
  code: string,
  name: string,
  status: string,
  token: string,
): Promise<ApiResult<AdminPlan>> {
  return request<AdminPlan>("/v1/admin/plans", {
    token,
    method: "POST",
    idempotencyKey: newIdempotencyKey(),
    body: { code, name, status },
  });
}

export function upsertFeature(
  key: string,
  appKey: string,
  name: string,
  description: string | null,
  defaultEnabled: boolean,
  token: string,
): Promise<ApiResult<AdminFeatureDefinition>> {
  return request<AdminFeatureDefinition>("/v1/admin/features", {
    token,
    method: "POST",
    idempotencyKey: newIdempotencyKey(),
    body: { key, appKey, name, description, defaultEnabled },
  });
}
