/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** Public mount of the SPA, for example `/bplaboral/app/`. */
  readonly VITE_BASE_PATH?: string;
  /** API prefix, for example `/bplaboral`; the generated paths include `/api/v1`. */
  readonly VITE_API_BASE_URL?: string;
  /** Platform OIDC authority, for example https://209-38-70-87.sslip.io. */
  readonly VITE_OIDC_AUTHORITY?: string;
  /** Public OIDC client id registered for this SPA. */
  readonly VITE_OIDC_CLIENT_ID?: string;
  /** Exact redirect URI registered in the platform OIDC client. */
  readonly VITE_OIDC_REDIRECT_URI?: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
