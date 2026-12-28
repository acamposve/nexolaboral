/**
 * NexoLaboral Platform — Entitlements client (reference implementation, F0.3).
 *
 * Contract rules implemented here (docs/SDK_INTEGRATION_CONTRACT.md):
 *  - Cache TTL <= 60s per (app, tenant, capability); the app and tenant scope is read from the
 *    current service token payload (unverified only for local cache scoping; the API verifies
 *    the signature) so two tenants sharing a client never share cached decisions.
 *  - Fail-closed: network error, timeout, 5xx or malformed body => denied, never cached.
 *  - Kill switch: an active kill switch is never cached (it must propagate immediately). The API
 *    sends source "kill_switch" and reason "kill_switch_active"; either marker prevents caching.
 *
 * No dependencies: uses fetch (Node 18+, all modern browsers).
 */

export interface EntitlementDecision {
  capabilityKey: string;
  allowed: boolean;
  reason: string;
  source: string;
}

export interface EvaluateOptions {
  /** Overrides the client-level correlation id for this request. */
  correlationId?: string;
}

interface CacheEntry {
  decision: EntitlementDecision;
  expiresAt: number;
}

export interface EntitlementsClientOptions {
  baseUrl: string;
  /** Service token v1.* issued for (app, tenant); the caller rotates it. */
  serviceToken: () => string;
  /** Cache TTL in milliseconds. Default 30_000, clamped to a maximum of 60_000. */
  cacheTtlMs?: number;
  /** Fetch timeout in milliseconds. Default 5_000. */
  timeoutMs?: number;
  /** Correlation id prefix. Default "sdk". */
  correlationPrefix?: string;
}

const MAX_CACHE_TTL_MS = 60_000;
const DEFAULT_CACHE_TTL_MS = 30_000;
const DEFAULT_TIMEOUT_MS = 5_000;

function isKillSwitch(decision: EntitlementDecision): boolean {
  return decision.source === "kill_switch" || decision.reason === "kill_switch_active";
}

/**
 * Extracts the (app, tenant) scope from a v1 service token without verifying its signature. The
 * value is used ONLY to partition the local cache; the API still authenticates the token. If the
 * payload cannot be read, the token string itself is used as the scope, so different credentials
 * can never share an entry.
 */
function cacheScopeForToken(token: string): string {
  const parts = token.split(".");
  if (parts.length === 3 && parts[0] === "v1") {
    try {
      const base64 = parts[1].replace(/-/g, "+").replace(/_/g, "/");
      const padded = base64 + "=".repeat((4 - (base64.length % 4)) % 4);
      const payload = JSON.parse(atob(padded)) as { app?: unknown; tid?: unknown };
      if (
        typeof payload.app === "string" &&
        payload.app.length > 0 &&
        typeof payload.tid === "string" &&
        payload.tid.length > 0
      ) {
        return `${payload.app}\u0000${payload.tid}`;
      }
    } catch {
      // Fall through to the token-scoped cache key below.
    }
  }

  return `token:${token}`;
}

export class EntitlementsClient {
  private readonly baseUrl: string;
  private readonly serviceToken: () => string;
  private readonly cacheTtlMs: number;
  private readonly timeoutMs: number;
  private readonly correlationPrefix: string;
  private readonly cache = new Map<string, CacheEntry>();

  constructor(options: EntitlementsClientOptions) {
    if (!options.baseUrl) {
      throw new Error("baseUrl is required");
    }

    if (typeof options.serviceToken !== "function") {
      throw new Error("serviceToken must be a function returning the current token");
    }

    this.baseUrl = options.baseUrl.replace(/\/+$/, "");
    this.serviceToken = options.serviceToken;
    this.cacheTtlMs = Math.min(
      Math.max(0, options.cacheTtlMs ?? DEFAULT_CACHE_TTL_MS),
      MAX_CACHE_TTL_MS,
    );
    this.timeoutMs = options.timeoutMs ?? DEFAULT_TIMEOUT_MS;
    this.correlationPrefix = options.correlationPrefix ?? "sdk";
  }

  /**
   * Evaluates one capability. Never throws: any failure resolves to a denied decision with
   * source "fail_closed" (contract rule: deny by default).
   */
  async evaluate(capabilityKey: string, options: EvaluateOptions = {}): Promise<EntitlementDecision> {
    const token = this.serviceToken();
    const cacheKey = `${cacheScopeForToken(token)}\u0000${capabilityKey}`;
    const cached = this.cache.get(cacheKey);
    const now = Date.now();
    if (cached && cached.expiresAt > now) {
      return cached.decision;
    }

    if (cached && cached.expiresAt <= now) {
      this.cache.delete(cacheKey);
    }

    try {
      const response = await this.request(token, [capabilityKey], options.correlationId);
      if (!response.ok) {
        // 401/403/429/5xx: fail closed, do not cache.
        return this.denied(capabilityKey, "fail_closed");
      }

      const payload = (await response.json()) as {
        decisions?: {
          capabilityKey: string;
          allowed: boolean;
          reason?: string;
          source?: string;
        }[];
      };

      const decision = payload.decisions?.find(
        (candidate) => candidate.capabilityKey === capabilityKey,
      );
      if (!decision) {
        // Malformed or incomplete response: fail closed, do not cache.
        return this.denied(capabilityKey, "fail_closed");
      }

      const result: EntitlementDecision = {
        capabilityKey: decision.capabilityKey,
        allowed: decision.allowed === true,
        reason: decision.reason ?? "",
        source: decision.source ?? "effective",
      };

      // Kill switch decisions must propagate immediately: never cache them.
      if (!isKillSwitch(result)) {
        this.cache.set(cacheKey, {
          decision: result,
          expiresAt: Date.now() + this.cacheTtlMs,
        });
      }

      return result;
    } catch {
      // Network error, timeout or JSON parse failure: fail closed, do not cache.
      return this.denied(capabilityKey, "fail_closed");
    }
  }

  /** Drops every cached decision. Useful after a token rotation. */
  clearCache(): void {
    this.cache.clear();
  }

  private denied(capabilityKey: string, source: string): EntitlementDecision {
    return {
      capabilityKey,
      allowed: false,
      reason: "Evaluation unavailable; denied by default.",
      source,
    };
  }

  private async request(
    token: string,
    capabilities: string[],
    correlationId?: string,
  ): Promise<Response> {
    const correlation = correlationId ?? this.newCorrelationId();
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), this.timeoutMs);

    try {
      return await fetch(`${this.baseUrl}/v1/entitlements/evaluate`, {
        method: "POST",
        headers: {
          Accept: "application/json",
          "Content-Type": "application/json",
          Authorization: `Bearer ${token}`,
          "X-Correlation-ID": correlation,
        },
        body: JSON.stringify({ capabilities }),
        signal: controller.signal,
      });
    } finally {
      clearTimeout(timeout);
    }
  }

  private newCorrelationId(): string {
    if (typeof crypto !== "undefined" && typeof crypto.randomUUID === "function") {
      return `${this.correlationPrefix}-${crypto.randomUUID()}`;
    }

    return `${this.correlationPrefix}-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
  }
}
