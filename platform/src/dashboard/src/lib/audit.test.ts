import { describe, expect, it } from "vitest";

import { buildAuditQuery } from "./audit";

describe("audit query builder", () => {
  it("returns an empty string without filters", () => {
    expect(buildAuditQuery({})).toBe("");
  });

  it("encodes tenant, correlation and validity filters", () => {
    const query = buildAuditQuery({
      tenantId: "11111111-1111-1111-1111-111111111111",
      correlationId: "corr:with/slash",
      occurredAfter: "2026-12-27T12:00:00.000Z",
      occurredBefore: "2026-12-28T12:00:00.000Z",
      limit: 50,
    });

    expect(query).toContain("tenantId=11111111-1111-1111-1111-111111111111");
    expect(query).toContain("correlationId=corr%3Awith%2Fslash");
    expect(query).toContain("occurredAfter=2026-12-27T12%3A00%3A00.000Z");
    expect(query).toContain("occurredBefore=2026-12-28T12%3A00%3A00.000Z");
    expect(query).toContain("limit=50");
  });
});
