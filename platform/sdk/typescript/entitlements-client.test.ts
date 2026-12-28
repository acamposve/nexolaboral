import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { EntitlementsClient } from "./entitlements-client";

type FetchMock = ReturnType<typeof vi.fn>;

const originalFetch = globalThis.fetch;

function okResponse(body: unknown): Response {
  return {
    ok: true,
    status: 200,
    json: async () => body,
  } as unknown as Response;
}

function makeClient(fetchMock: FetchMock, overrides: Record<string, unknown> = {}) {
  return new EntitlementsClient({
    baseUrl: "https://platform.test",
    serviceToken: () => "v1.test-token",
    ...overrides,
  });
}

function serviceTokenFor(tenantId: string, appKey = "avila"): string {
  const payload = btoa(
    JSON.stringify({
      app: appKey,
      tid: tenantId,
      iat: 0,
      exp: 9_999_999_999,
      jti: Math.random().toString(36).slice(2),
    }),
  )
    .replace(/\+/g, "-")
    .replace(/\//g, "_")
    .replace(/=+$/g, "");
  return `v1.${payload}.signature`;
}

describe("EntitlementsClient", () => {
  let fetchMock: FetchMock;

  beforeEach(() => {
    fetchMock = vi.fn();
    globalThis.fetch = fetchMock as unknown as typeof fetch;
  });

  afterEach(() => {
    globalThis.fetch = originalFetch;
    vi.restoreAllMocks();
  });

  it("returns the allowed decision and caches it within the TTL", async () => {
    const client = makeClient(fetchMock);
    fetchMock.mockResolvedValueOnce(
      okResponse({
        tenantId: "t1",
        appKey: "avila",
        decisions: [
          {
            capabilityKey: "avila.sales.invoice.issue",
            allowed: true,
            reason: "plan entitlement",
            source: "effective",
          },
        ],
      }),
    );

    const first = await client.evaluate("avila.sales.invoice.issue");
    expect(first.allowed).toBe(true);
    expect(first.source).toBe("effective");
    expect(fetchMock).toHaveBeenCalledTimes(1);

    const second = await client.evaluate("avila.sales.invoice.issue");
    expect(second.allowed).toBe(true);
    expect(fetchMock).toHaveBeenCalledTimes(1); // served from cache
  });

  it("fails closed on network error and does not cache the failure", async () => {
    const client = makeClient(fetchMock);
    fetchMock.mockRejectedValueOnce(new Error("network down"));
    fetchMock.mockResolvedValueOnce(
      okResponse({
        decisions: [
          { capabilityKey: "avila.sales.invoice.issue", allowed: true, source: "effective" },
        ],
      }),
    );

    const failed = await client.evaluate("avila.sales.invoice.issue");
    expect(failed.allowed).toBe(false);
    expect(failed.source).toBe("fail_closed");

    const recovered = await client.evaluate("avila.sales.invoice.issue");
    expect(recovered.allowed).toBe(true);
  });

  it("fails closed on 5xx without caching", async () => {
    const client = makeClient(fetchMock);
    fetchMock.mockResolvedValueOnce({ ok: false, status: 503 } as unknown as Response);
    fetchMock.mockResolvedValueOnce(
      okResponse({
        decisions: [
          { capabilityKey: "avila.sales.invoice.issue", allowed: true, source: "effective" },
        ],
      }),
    );

    const failed = await client.evaluate("avila.sales.invoice.issue");
    expect(failed.allowed).toBe(false);
    expect(failed.source).toBe("fail_closed");

    const recovered = await client.evaluate("avila.sales.invoice.issue");
    expect(recovered.allowed).toBe(true);
  });

  it("fails closed on malformed body", async () => {
    const client = makeClient(fetchMock);
    fetchMock.mockResolvedValueOnce(okResponse({ unexpected: true }));

    const decision = await client.evaluate("avila.sales.invoice.issue");
    expect(decision.allowed).toBe(false);
    expect(decision.source).toBe("fail_closed");
  });

  it("does not cache kill switch decisions", async () => {
    const client = makeClient(fetchMock);
    fetchMock.mockResolvedValueOnce(
      okResponse({
        decisions: [
          {
            capabilityKey: "avila.sales.invoice.issue",
            allowed: false,
            reason: "kill switch active",
            source: "kill_switch",
          },
        ],
      }),
    );
    fetchMock.mockResolvedValueOnce(
      okResponse({
        decisions: [
          { capabilityKey: "avila.sales.invoice.issue", allowed: true, source: "effective" },
        ],
      }),
    );

    const killed = await client.evaluate("avila.sales.invoice.issue");
    expect(killed.allowed).toBe(false);
    expect(killed.source).toBe("kill_switch");

    const recovered = await client.evaluate("avila.sales.invoice.issue");
    expect(recovered.allowed).toBe(true);
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it("scopes the cache by app and tenant from the current service token", async () => {
    let currentToken = serviceTokenFor("tenant-a", "avila");
    const client = makeClient(fetchMock, { serviceToken: () => currentToken });
    fetchMock
      .mockResolvedValueOnce(
        okResponse({
          decisions: [
            { capabilityKey: "avila.sales.invoice.issue", allowed: true, source: "effective" },
          ],
        }),
      )
      .mockResolvedValueOnce(
        okResponse({
          decisions: [
            {
              capabilityKey: "avila.sales.invoice.issue",
              allowed: false,
              reason: "plan_entitlement_missing",
              source: "plan_entitlement",
            },
          ],
        }),
      );

    const first = await client.evaluate("avila.sales.invoice.issue");
    currentToken = serviceTokenFor("tenant-b", "avila");
    const second = await client.evaluate("avila.sales.invoice.issue");

    expect(first.allowed).toBe(true);
    expect(second.allowed).toBe(false);
    expect(second.source).toBe("plan_entitlement");
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it("does not share the cache between apps", async () => {
    let currentToken = serviceTokenFor("tenant-a", "avila");
    const client = makeClient(fetchMock, { serviceToken: () => currentToken });
    fetchMock
      .mockResolvedValueOnce(
        okResponse({
          decisions: [
            { capabilityKey: "shared.capability", allowed: true, source: "effective" },
          ],
        }),
      )
      .mockResolvedValueOnce(
        okResponse({
          decisions: [
            {
              capabilityKey: "shared.capability",
              allowed: false,
              reason: "feature_app_mismatch",
              source: "feature_definition",
            },
          ],
        }),
      );

    const first = await client.evaluate("shared.capability");
    currentToken = serviceTokenFor("tenant-a", "bplaboral");
    const second = await client.evaluate("shared.capability");

    expect(first.allowed).toBe(true);
    expect(second.allowed).toBe(false);
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it("does not cache a kill switch response even when only reason is present", async () => {
    const client = makeClient(fetchMock);
    fetchMock.mockResolvedValueOnce(
      okResponse({
        decisions: [
          {
            capabilityKey: "avila.sales.invoice.issue",
            allowed: false,
            reason: "kill_switch_active",
          },
        ],
      }),
    );
    fetchMock.mockResolvedValueOnce(
      okResponse({
        decisions: [
          { capabilityKey: "avila.sales.invoice.issue", allowed: true, source: "effective" },
        ],
      }),
    );

    const killed = await client.evaluate("avila.sales.invoice.issue");
    expect(killed.allowed).toBe(false);
    expect(killed.source).toBe("effective"); // absent source defaults, but reason still marks it

    const recovered = await client.evaluate("avila.sales.invoice.issue");
    expect(recovered.allowed).toBe(true);
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it("clamps the cache TTL to 60 seconds", () => {
    const client = makeClient(fetchMock, { cacheTtlMs: 600_000 });
    // @ts-expect-error accessing private field for the contract assertion
    expect(client.cacheTtlMs).toBe(60_000);
  });

  it("sends the service token and a correlation id", async () => {
    const client = makeClient(fetchMock);
    fetchMock.mockResolvedValueOnce(okResponse({ decisions: [] }));

    await client.evaluate("avila.sales.invoice.issue");

    const [, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    const headers = init.headers as Record<string, string>;
    expect(headers.Authorization).toBe("Bearer v1.test-token");
    expect(headers["X-Correlation-ID"]).toMatch(/^sdk-/);
  });
});
