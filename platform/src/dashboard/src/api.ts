import type {
  AdminApp,
  AdminTenant,
  AdminTenantFeatures,
  ApiResult,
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

function newCorrelationId(): string {
  if (typeof crypto !== "undefined" && typeof crypto.randomUUID === "function") {
    return crypto.randomUUID();
  }

  // HTTP stage hosts are not secure contexts; correlation is an audit locator, not a secret.
  return `web-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
}

interface RequestOptions {
  token?: string;
  method?: "GET" | "POST" | "PUT" | "PATCH";
  body?: unknown;
}

async function request<T>(path: string, options: RequestOptions = {}): Promise<ApiResult<T>> {
  const correlationId = newCorrelationId();
  const headers = new Headers({
    Accept: "application/json",
    "X-Correlation-ID": correlationId,
  });

  if (options.token) {
    headers.set("Authorization", `Bearer ${options.token}`);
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
  return { data, correlationId: responseCorrelationId };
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

export function setTenantFlag(
  tenantId: string,
  featureKey: string,
  enabled: boolean,
  token: string,
  reason: string,
): Promise<ApiResult<unknown>> {
  return request<unknown>(`/v1/admin/tenants/${tenantId}/flags/${encodeURIComponent(featureKey)}`, {
    token,
    method: "PUT",
    body: { enabled, reason },
  });
}
