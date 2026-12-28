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
