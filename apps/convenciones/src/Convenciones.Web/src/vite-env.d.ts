/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** Base URL of the API, for example http://localhost:5000. Empty means same origin. */
  readonly VITE_API_BASE_URL?: string;
  /** Public URL path of the SPA, for example `/` or `/convenciones/`. */
  readonly VITE_BASE_PATH?: string;
  /** Platform OIDC authority, for example https://209-38-70-87.sslip.io. Public by design. */
  readonly VITE_OIDC_AUTHORITY?: string;
  /** Public OIDC client id registered for this SPA. */
  readonly VITE_OIDC_CLIENT_ID?: string;
  /** Exact redirect URI registered in the platform OIDC client. */
  readonly VITE_OIDC_REDIRECT_URI?: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
