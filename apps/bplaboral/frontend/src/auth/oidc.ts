export interface OidcConfig {
  authority: string;
  clientId: string;
  redirectUri: string;
}

export interface OidcTokens {
  accessToken: string;
  idToken: string;
  refreshToken?: string;
}

interface PendingAuthorization {
  state: string;
  verifier: string;
  nonce: string;
}

interface TokenResponse {
  access_token?: string;
  id_token?: string;
  refresh_token?: string;
  error?: string;
}

export interface OidcDependencies {
  fetch?: typeof fetch;
  storage?: Pick<Storage, "getItem" | "setItem" | "removeItem">;
  navigate?: (url: string) => void;
}

const PKCE_STORAGE_KEY = "bplaboral.oidc.pkce";
const SCOPE = "openid profile email roles offline_access";

/**
 * Reads the public OIDC settings. No setting keeps the local login flow; a partial setting is
 * rejected instead of silently disabling the platform login.
 */
export function readOidcConfig(env: ImportMetaEnv = import.meta.env): OidcConfig | null {
  const authority = env.VITE_OIDC_AUTHORITY?.trim();
  const clientId = env.VITE_OIDC_CLIENT_ID?.trim();
  const redirectUri = env.VITE_OIDC_REDIRECT_URI?.trim();

  if (!authority && !clientId && !redirectUri) {
    return null;
  }

  if (!authority || !clientId || !redirectUri) {
    throw new Error(
      "La configuración OIDC está incompleta: defina VITE_OIDC_AUTHORITY, " +
        "VITE_OIDC_CLIENT_ID y VITE_OIDC_REDIRECT_URI.",
    );
  }

  return {
    authority: authority.replace(/\/+$/, ""),
    clientId,
    redirectUri,
  };
}

export function createOidcClient(
  config: OidcConfig,
  dependencies: OidcDependencies = {},
): OidcAuthClient {
  return new OidcAuthClient(config, dependencies);
}

/**
 * Authorization Code + PKCE client for the platform provider. Tokens stay in memory only; the
 * short-lived PKCE transaction (state, verifier, nonce) is the only value kept in sessionStorage.
 */
export class OidcAuthClient {
  private readonly authority: string;
  private readonly clientId: string;
  private readonly redirectUri: string;
  private readonly fetchImpl: typeof fetch;
  private readonly storage: Pick<Storage, "getItem" | "setItem" | "removeItem">;
  private readonly navigate: (url: string) => void;

  constructor(config: OidcConfig, dependencies: OidcDependencies = {}) {
    this.authority = config.authority.replace(/\/+$/, "");
    this.clientId = config.clientId;
    this.redirectUri = config.redirectUri;
    this.fetchImpl = dependencies.fetch ?? globalThis.fetch.bind(globalThis);
    this.storage = dependencies.storage ?? window.sessionStorage;
    this.navigate = dependencies.navigate ?? ((url) => window.location.assign(url));
  }

  async signIn(): Promise<void> {
    const state = randomBase64Url(16);
    const verifier = randomBase64Url(32);
    const nonce = randomBase64Url(16);
    const challenge = await sha256Base64Url(verifier);

    this.storage.setItem(
      PKCE_STORAGE_KEY,
      JSON.stringify({ state, verifier, nonce } satisfies PendingAuthorization),
    );

    const url = new URL(`${this.authority}/connect/authorize`);
    url.search = new URLSearchParams({
      client_id: this.clientId,
      response_type: "code",
      scope: SCOPE,
      redirect_uri: this.redirectUri,
      state,
      nonce,
      code_challenge: challenge,
      code_challenge_method: "S256",
    }).toString();

    this.navigate(url.toString());
  }

  /**
   * Consumes the authorization-code callback. Returns null for an unrelated URL, so a page that
   * loads without a callback is a no-op rather than an error.
   */
  async completeAuthRedirect(url: string): Promise<OidcTokens | null> {
    const parsed = new URL(url);
    const callback = new URL(this.redirectUri);

    if (parsed.origin !== callback.origin || parsed.pathname !== callback.pathname) {
      return null;
    }

    const error = parsed.searchParams.get("error");
    const code = parsed.searchParams.get("code");
    const state = parsed.searchParams.get("state");

    if (error === null && code === null) {
      return null;
    }

    const pending = this.readPendingAuthorization();
    if (error !== null) {
      this.clearPendingAuthorization();
      throw new Error("El proveedor de identidad rechazó el inicio de sesión.");
    }

    if (code === null) {
      this.clearPendingAuthorization();
      throw new Error("El proveedor no devolvió el código de autorización.");
    }

    if (pending === null) {
      this.clearPendingAuthorization();
      throw new Error("No se encontró el estado del inicio de sesión.");
    }

    if (state === null || state !== pending.state) {
      this.clearPendingAuthorization();
      throw new Error("El estado del inicio de sesión no coincide.");
    }

    let response: Response;
    try {
      response = await this.fetchImpl(`${this.authority}/connect/token`, {
        method: "POST",
        headers: { "Content-Type": "application/x-www-form-urlencoded" },
        body: new URLSearchParams({
          grant_type: "authorization_code",
          code,
          redirect_uri: this.redirectUri,
          client_id: this.clientId,
          code_verifier: pending.verifier,
        }),
      });
    } catch {
      this.clearPendingAuthorization();
      throw new Error("No se pudo contactar al proveedor de identidad.");
    }

    let payload: TokenResponse;
    try {
      payload = (await response.json()) as TokenResponse;
    } catch {
      this.clearPendingAuthorization();
      throw new Error("La respuesta del proveedor no es válida.");
    }

    if (
      !response.ok ||
      typeof payload.access_token !== "string" ||
      payload.access_token === "" ||
      typeof payload.id_token !== "string" ||
      payload.id_token === ""
    ) {
      this.clearPendingAuthorization();
      throw new Error(payload.error ?? "No se pudo completar el inicio de sesión.");
    }

    try {
      validateIdToken(payload.id_token, pending.nonce, this.authority, this.clientId);
    } catch (failure) {
      this.clearPendingAuthorization();
      throw failure;
    }

    this.clearPendingAuthorization();
    return {
      accessToken: payload.access_token,
      idToken: payload.id_token,
      refreshToken: payload.refresh_token,
    };
  }

  private readPendingAuthorization(): PendingAuthorization | null {
    const raw = this.storage.getItem(PKCE_STORAGE_KEY);
    if (raw === null) {
      return null;
    }

    try {
      const parsed = JSON.parse(raw) as Partial<PendingAuthorization>;
      if (
        typeof parsed.state === "string" &&
        typeof parsed.verifier === "string" &&
        typeof parsed.nonce === "string"
      ) {
        return { state: parsed.state, verifier: parsed.verifier, nonce: parsed.nonce };
      }
    } catch {
      // Treated as absent below.
    }

    return null;
  }

  private clearPendingAuthorization(): void {
    this.storage.removeItem(PKCE_STORAGE_KEY);
  }
}

function validateIdToken(
  idToken: string,
  expectedNonce: string,
  authority: string,
  clientId: string,
): void {
  const payload = readJwtPayload(idToken);
  if (payload === null) {
    throw new Error("El token de identidad del proveedor no es válido.");
  }

  if (typeof payload.nonce !== "string" || payload.nonce !== expectedNonce) {
    throw new Error("El nonce del inicio de sesión no coincide.");
  }

  if (typeof payload.iss !== "string" || normalizeOrigin(payload.iss) !== authority) {
    throw new Error("El emisor del token de identidad no coincide.");
  }

  const audiences = Array.isArray(payload.aud) ? payload.aud : [payload.aud];
  if (!audiences.includes(clientId)) {
    throw new Error("La audiencia del token de identidad no coincide.");
  }
}

function readJwtPayload(token: string): Record<string, unknown> | null {
  const parts = token.split(".");
  if (parts.length !== 3 || parts[1] === undefined) {
    return null;
  }

  try {
    const decoded = base64UrlDecode(parts[1]);
    return JSON.parse(new TextDecoder().decode(decoded)) as Record<string, unknown>;
  } catch {
    return null;
  }
}

function normalizeOrigin(value: string): string {
  return value.replace(/\/+$/, "");
}

function randomBase64Url(byteCount: number): string {
  const bytes = new Uint8Array(byteCount);
  globalThis.crypto.getRandomValues(bytes);
  return base64Url(bytes);
}

async function sha256Base64Url(value: string): Promise<string> {
  const digest = await globalThis.crypto.subtle.digest("SHA-256", new TextEncoder().encode(value));
  return base64Url(new Uint8Array(digest));
}

function base64Url(bytes: Uint8Array): string {
  let binary = "";
  for (const byte of bytes) {
    binary += String.fromCharCode(byte);
  }

  return btoa(binary).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

function base64UrlDecode(value: string): Uint8Array {
  const padded = value
    .replace(/-/g, "+")
    .replace(/_/g, "/")
    .padEnd(value.length + ((4 - (value.length % 4)) % 4), "=");
  const binary = atob(padded);
  return Uint8Array.from(binary, (character) => character.charCodeAt(0));
}
