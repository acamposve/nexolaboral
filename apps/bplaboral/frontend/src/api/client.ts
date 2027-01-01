import createFetch from "openapi-fetch";

import type { paths } from "./schema";

/**
 * Same-origin typed client (A-004). The session is an HttpOnly cookie; only the CSRF
 * request token is kept in memory and sent as X-CSRF-TOKEN on unsafe methods.
 */
let csrfToken = "";

export function setCsrfToken(token: string): void {
  csrfToken = token;
}

export function getCsrfToken(): string {
  return csrfToken;
}

/**
 * Resolves the API base from a build-time setting. A relative value such as `/bplaboral` joins
 * the current origin; an empty value preserves the historical same-origin root. The generated
 * paths already contain `/api/v1`, so callers must not append another `/api`.
 */
export function resolveApiBaseUrl(value: string | undefined, origin: string): string {
  const configured = value?.trim();
  if (!configured) {
    return origin;
  }

  if (/^https?:\/\//i.test(configured)) {
    return configured.replace(/\/+$/, "");
  }

  const path = configured.startsWith("/") ? configured : `/${configured}`;
  return `${origin}${path}`.replace(/\/+$/, "");
}

export const api = createFetch<paths>({
  baseUrl: resolveApiBaseUrl(
    import.meta.env.VITE_API_BASE_URL,
    typeof window === "undefined" ? "" : window.location.origin,
  ),
});

api.use({
  onRequest({ request }) {
    const method = request.method.toUpperCase();
    if (method !== "GET" && method !== "HEAD" && method !== "OPTIONS" && csrfToken) {
      request.headers.set("X-CSRF-TOKEN", csrfToken);
    }
    return request;
  },
});
