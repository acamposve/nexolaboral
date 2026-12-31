/**
 * Normalizes the public base path for Vite's `base` option. The value is a URL path, not an origin:
 * `/` for a root deployment, or `/convenciones/` for the staging path prefix.
 */
export function normalizeBasePath(value: string | undefined): string {
  const trimmed = (value ?? '').trim();

  if (trimmed === '' || trimmed === '/') {
    return '/';
  }

  return `/${trimmed.replace(/^\/+|\/+$/g, '')}/`;
}

/**
 * The matching basename for the SPA router. Vite exposes the normalized base as `BASE_URL`.
 */
export function routerBasename(baseUrl: string): string {
  const trimmed = baseUrl.trim();

  if (trimmed === '' || trimmed === '/') {
    return '/';
  }

  return `/${trimmed.replace(/^\/+|\/+$/g, '')}`;
}
