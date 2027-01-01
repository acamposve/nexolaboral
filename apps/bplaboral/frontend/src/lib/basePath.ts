/**
 * Normalizes a Vite base path to one leading and one trailing slash. The default keeps the SPA
 * mounted at `/app/` for local development and the existing tests.
 */
export function normalizeBasePath(value: string | undefined): string {
  const raw = (value ?? "/app/").trim();
  if (raw === "" || raw === "/") {
    return "/";
  }

  const withLeading = raw.startsWith("/") ? raw : `/${raw}`;
  return withLeading.endsWith("/") ? withLeading : `${withLeading}/`;
}
