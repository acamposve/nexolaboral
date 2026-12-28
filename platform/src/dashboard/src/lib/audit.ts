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

  if (filters.cursorId) {
    params.set("cursorId", filters.cursorId);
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
 * (occurred_at DESC, id DESC), so the cursor is the composite (occurredAt, id) of the last row of
 * the current page: the next page continues strictly before that instant, and rows sharing the
 * cursor timestamp are only returned when their id sorts strictly before the cursor id. This makes
 * pagination deterministic even when several events share the same timestamp. Returns null when
 * the current page is empty or shorter than the page size, which means there is nothing more to
 * fetch.
 */
export function buildNextAuditPageFilters(
  currentFilters: AuditFilters,
  currentResults: { occurredAt: string; id: string }[],
  pageSize: number,
): AuditFilters | null {
  if (currentResults.length < pageSize) {
    return null;
  }

  const lastRow = currentResults[currentResults.length - 1];
  if (!lastRow?.occurredAt || !lastRow.id) {
    return null;
  }

  // The API window is [occurredAfter, occurredBefore), so the cursor is exclusive and no row is
  // repeated between pages. If the user already set an upper bound, keep the tighter of the two.
  const existingBefore = currentFilters.occurredBefore;
  const cursorBefore =
    existingBefore && existingBefore < lastRow.occurredAt ? existingBefore : lastRow.occurredAt;

  return {
    ...currentFilters,
    occurredBefore: cursorBefore,
    cursorId: lastRow.id,
    limit: pageSize,
  };
}
