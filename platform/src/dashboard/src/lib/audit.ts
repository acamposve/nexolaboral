import type { AuditFilters } from "../types";

export function buildAuditQuery(filters: AuditFilters): string {
  const params = new URLSearchParams();

  if (filters.tenantId) {
    params.set("tenantId", filters.tenantId);
  }

  if (filters.correlationId) {
    params.set("correlationId", filters.correlationId);
  }

  if (filters.occurredAfter) {
    params.set("occurredAfter", filters.occurredAfter);
  }

  if (filters.occurredBefore) {
    params.set("occurredBefore", filters.occurredBefore);
  }

  if (filters.appKey) {
    params.set("appKey", filters.appKey);
  }

  if (filters.limit !== undefined) {
    params.set("limit", String(filters.limit));
  }

  const query = params.toString();
  return query ? `?${query}` : "";
}

/**
 * Builds the filters for the next page of an audit listing. The audit log is ordered by
 * occurred_at DESC, so the cursor is the occurredAt of the last row of the current page: the next
 * page continues strictly before that instant. Returns null when the current page is empty or
 * shorter than the page size, which means there is nothing more to fetch.
 */
export function buildNextAuditPageFilters(
  currentFilters: AuditFilters,
  currentResults: { occurredAt: string }[],
  pageSize: number,
): AuditFilters | null {
  if (currentResults.length < pageSize) {
    return null;
  }

  const lastOccurredAt = currentResults[currentResults.length - 1]?.occurredAt;
  if (!lastOccurredAt) {
    return null;
  }

  // The API window is [occurredAfter, occurredBefore), so the cursor is exclusive and no row is
  // repeated between pages. If the user already set an upper bound, keep the tighter of the two.
  const existingBefore = currentFilters.occurredBefore;
  const cursorBefore =
    existingBefore && existingBefore < lastOccurredAt ? existingBefore : lastOccurredAt;

  return {
    ...currentFilters,
    occurredBefore: cursorBefore,
    limit: pageSize,
  };
}
