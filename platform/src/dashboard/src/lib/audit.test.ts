import { describe, expect, it } from "vitest";

import { buildAuditQuery, buildNextAuditPageFilters } from "./audit";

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

describe("audit pagination cursor", () => {
  const pageSize = 3;

  it("returns null when the page is not full", () => {
    const next = buildNextAuditPageFilters(
      { limit: pageSize },
      [{ occurredAt: "2026-12-28T10:00:00.000Z", id: "id-1" }],
      pageSize,
    );
    expect(next).toBeNull();
  });

  it("cursors on the last row (occurredAt, id) for a full page", () => {
    const results = [
      { occurredAt: "2026-12-28T10:00:00.000Z", id: "id-1" },
      { occurredAt: "2026-12-28T09:00:00.000Z", id: "id-2" },
      { occurredAt: "2026-12-28T08:00:00.000Z", id: "id-3" },
    ];

    const next = buildNextAuditPageFilters({ limit: pageSize }, results, pageSize);
    expect(next?.occurredBefore).toBe("2026-12-28T08:00:00.000Z");
    expect(next?.cursorId).toBe("id-3");
    expect(next?.limit).toBe(pageSize);
  });

  it("keeps the tighter upper bound when the user set one", () => {
    const results = [
      { occurredAt: "2026-12-28T10:00:00.000Z", id: "id-1" },
      { occurredAt: "2026-12-28T09:00:00.000Z", id: "id-2" },
      { occurredAt: "2026-12-28T08:00:00.000Z", id: "id-3" },
    ];

    const next = buildNextAuditPageFilters(
      { limit: pageSize, occurredBefore: "2026-12-28T09:30:00.000Z" },
      results,
      pageSize,
    );
    expect(next?.occurredBefore).toBe("2026-12-28T08:00:00.000Z");
    expect(next?.cursorId).toBe("id-3");
  });

  it("returns null for an empty page", () => {
    const next = buildNextAuditPageFilters({ limit: pageSize }, [], pageSize);
    expect(next).toBeNull();
  });

  it("returns null when the last row has no id", () => {
    const next = buildNextAuditPageFilters(
      { limit: pageSize },
      [
        { occurredAt: "2026-12-28T10:00:00.000Z", id: "id-1" },
        { occurredAt: "2026-12-28T09:00:00.000Z", id: "id-2" },
        { occurredAt: "2026-12-28T08:00:00.000Z", id: "" },
      ],
      pageSize,
    );
    expect(next).toBeNull();
  });
});
