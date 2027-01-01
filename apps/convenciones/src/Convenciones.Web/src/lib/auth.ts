import { AuthError } from './errors';

/**
 * The authentication boundary the application depends on.
 *
 * The deployment uses the platform OIDC provider with Authorization Code + PKCE. Tokens stay in
 * memory; the only value written to sessionStorage is the short-lived PKCE transaction (state,
 * verifier, nonce) needed to survive the redirect to the provider.
 */
export interface OidcUserInfo {
  sub: string;
  email?: string;
  email_verified?: boolean;
  name?: string;
  role?: string | string[];
  tenant_id?: string | string[];
}

export interface AuthClient {
  readonly isConfigured: boolean;
  signIn(): Promise<void>;
  /** Development-only path: accept a token already minted for a real API account. */
  signInWithToken?(token: string): Promise<void>;
  signOut(): Promise<void>;
  getAccessToken(): Promise<string | null>;
  /**
   * Consumes an OIDC callback. Returns true only when the URL has the exact origin and pathname of
   * this client's redirect URI and carried a code or an error; unrelated URLs are a no-op.
   */
  completeAuthRedirect(url: string): Promise<boolean>;
  getUserInfo(): Promise<OidcUserInfo | null>;
}

export interface OidcConfig {
  authority: string;
  clientId: string;
  redirectUri: string;
}

export interface OidcDependencies {
  fetch?: typeof fetch;
  storage?: Pick<Storage, 'getItem' | 'setItem' | 'removeItem'>;
  navigate?: (url: string) => void;
}

interface TokenResponse {
  access_token?: string;
  id_token?: string;
  refresh_token?: string;
  expires_in?: number;
  error?: string;
}

interface PendingAuthorization {
  state: string;
  verifier: string;
  nonce: string;
}

const PKCE_STORAGE_KEY = 'convenciones.oidc.pkce';
const SCOPE = 'openid profile email roles offline_access';

/**
 * OIDC Authorization Code + PKCE client for the platform provider.
 *
 * Access, ID and refresh tokens live in memory only. A page reload loses the session; the security
 * model deliberately prefers that to keeping bearer tokens in browser storage.
 */
export class OidcAuthClient implements AuthClient {
  readonly isConfigured = true;

  private readonly authority: string;
  private readonly clientId: string;
  private readonly redirectUri: string;
  private readonly fetchImpl: typeof fetch;
  private readonly storage: Pick<Storage, 'getItem' | 'setItem' | 'removeItem'>;
  private readonly navigate: (url: string) => void;

  private accessToken: string | null = null;
  private accessTokenExpiresAt: number | null = null;
  private idToken: string | null = null;
  private refreshToken: string | null = null;
  private userInfo: OidcUserInfo | null = null;

  constructor(config: OidcConfig, dependencies: OidcDependencies = {}) {
    this.authority = config.authority.replace(/\/+$/, '');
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
      response_type: 'code',
      scope: SCOPE,
      redirect_uri: this.redirectUri,
      state,
      code_challenge: challenge,
      code_challenge_method: 'S256',
      nonce,
    }).toString();

    this.navigate(url.toString());
  }

  async signInWithToken(token: string): Promise<void> {
    const trimmed = token.trim();

    if (trimmed === '') {
      throw new AuthError('validation_failed', 'El token no puede estar vacío.');
    }

    this.clearTokens();
    this.clearPendingAuthorization();
    this.accessToken = trimmed;
  }

  async signOut(): Promise<void> {
    const idToken = this.idToken;
    this.clearTokens();
    this.clearPendingAuthorization();

    if (idToken === null) {
      this.navigate(this.publicLoginUrl());
      return;
    }

    const url = new URL(`${this.authority}/connect/logout`);
    url.searchParams.set('id_token_hint', idToken);
    url.searchParams.set('post_logout_redirect_uri', this.publicLoginUrl());
    this.navigate(url.toString());
  }

  async getAccessToken(): Promise<string | null> {
    if (this.accessToken !== null && !this.accessTokenExpiresAtSoon()) {
      return this.accessToken;
    }

    if (this.refreshToken === null) {
      return null;
    }

    return this.refresh();
  }

  async completeAuthRedirect(url: string): Promise<boolean> {
    const parsed = new URL(url);
    const callback = new URL(this.redirectUri);

    if (parsed.origin !== callback.origin || parsed.pathname !== callback.pathname) {
      return false;
    }

    const error = parsed.searchParams.get('error');
    const code = parsed.searchParams.get('code');
    const state = parsed.searchParams.get('state');

    if (error === null && code === null) {
      return false;
    }

    const pending = this.readPendingAuthorization();

    if (error !== null) {
      this.clearPendingAuthorization();
      throw new AuthError(error, 'El proveedor de identidad rechazó el inicio de sesión.');
    }

    if (code === null) {
      this.clearPendingAuthorization();
      throw new AuthError('auth_code_missing', 'El proveedor no devolvió el código de autorización.');
    }

    if (pending === null) {
      this.clearPendingAuthorization();
      throw new AuthError('auth_state_missing', 'No se encontró el estado del inicio de sesión.');
    }

    if (state === null || state !== pending.state) {
      this.clearPendingAuthorization();
      throw new AuthError('auth_state_mismatch', 'El estado del inicio de sesión no coincide.');
    }

    let response: Response;

    try {
      response = await this.fetchImpl(`${this.authority}/connect/token`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
        body: new URLSearchParams({
          grant_type: 'authorization_code',
          code,
          redirect_uri: this.redirectUri,
          client_id: this.clientId,
          code_verifier: pending.verifier,
        }),
      });
    } catch {
      this.clearPendingAuthorization();
      throw new AuthError('token_exchange_failed', 'No se pudo contactar al proveedor de identidad.');
    }

    let tokens: TokenResponse;

    try {
      tokens = await readTokenResponse(response);
    } catch (failure) {
      this.clearPendingAuthorization();
      throw failure;
    }

    try {
      validateIdTokenNonce(tokens, pending.nonce);
    } catch (failure) {
      this.clearPendingAuthorization();
      throw failure;
    }

    this.storeTokens(tokens);
    this.clearPendingAuthorization();

    try {
      await this.loadUserInfo();
    } catch (failure) {
      this.clearTokens();
      throw failure;
    }

    return true;
  }

  async getUserInfo(): Promise<OidcUserInfo | null> {
    return this.userInfo;
  }

  private async refresh(): Promise<string | null> {
    let response: Response;

    try {
      response = await this.fetchImpl(`${this.authority}/connect/token`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
        body: new URLSearchParams({
          grant_type: 'refresh_token',
          refresh_token: this.refreshToken!,
          client_id: this.clientId,
        }),
      });
    } catch {
      this.clearTokens();
      return null;
    }

    if (!response.ok) {
      this.clearTokens();
      return null;
    }

    try {
      const tokens = await response.json() as TokenResponse;

      if (typeof tokens.access_token !== 'string' || tokens.access_token === '') {
        this.clearTokens();
        return null;
      }

      this.storeTokens(tokens);
      return this.accessToken;
    } catch {
      this.clearTokens();
      return null;
    }
  }

  private async loadUserInfo(): Promise<void> {
    if (this.accessToken === null) {
      this.userInfo = null;
      return;
    }

    let response: Response;

    try {
      response = await this.fetchImpl(`${this.authority}/connect/userinfo`, {
        headers: {
          Accept: 'application/json',
          Authorization: `Bearer ${this.accessToken}`,
        },
      });
    } catch {
      throw new AuthError('userinfo_failed', 'No se pudo contactar al proveedor de identidad.');
    }

    if (!response.ok) {
      throw new AuthError('userinfo_failed', 'No se pudo leer el perfil del proveedor.');
    }

    this.userInfo = await response.json() as OidcUserInfo;
  }

  private storeTokens(tokens: TokenResponse): void {
    if (typeof tokens.access_token === 'string' && tokens.access_token !== '') {
      this.accessToken = tokens.access_token;
      this.accessTokenExpiresAt = Date.now() + (tokens.expires_in ?? 600) * 1000;
    }

    if (typeof tokens.id_token === 'string' && tokens.id_token !== '') {
      this.idToken = tokens.id_token;
    }

    if (typeof tokens.refresh_token === 'string' && tokens.refresh_token !== '') {
      this.refreshToken = tokens.refresh_token;
    }
  }

  private accessTokenExpiresAtSoon(): boolean {
    return this.accessTokenExpiresAt !== null && Date.now() >= this.accessTokenExpiresAt - 30_000;
  }

  private clearTokens(): void {
    this.accessToken = null;
    this.accessTokenExpiresAt = null;
    this.idToken = null;
    this.refreshToken = null;
    this.userInfo = null;
  }

  private publicLoginUrl(): string {
    const redirect = new URL(this.redirectUri);
    const callbackSuffix = '/auth/callback';
    const basePath = redirect.pathname.endsWith(callbackSuffix)
      ? redirect.pathname.slice(0, -callbackSuffix.length)
      : '';
    const login = new URL(redirect.origin);
    login.pathname = `${basePath}/login`;
    return login.toString();
  }

  private clearPendingAuthorization(): void {
    this.storage.removeItem(PKCE_STORAGE_KEY);
  }

  private readPendingAuthorization(): PendingAuthorization | null {
    const raw = this.storage.getItem(PKCE_STORAGE_KEY);

    if (raw === null) {
      return null;
    }

    try {
      const parsed = JSON.parse(raw) as Partial<PendingAuthorization>;

      if (
        typeof parsed.state === 'string'
        && typeof parsed.verifier === 'string'
        && typeof parsed.nonce === 'string'
      ) {
        return { state: parsed.state, verifier: parsed.verifier, nonce: parsed.nonce };
      }
    } catch {
      // Fall through: an unreadable transaction is treated as missing.
    }

    return null;
  }
}

/**
 * Used when no OIDC client is configured. It fails closed: sign-in is refused with
 * `auth_not_configured`. The development token path remains available so the SPA can be exercised
 * against a real API with a token minted elsewhere.
 */
export class UnconfiguredAuthClient implements AuthClient {
  readonly isConfigured = false;
  private token: string | null = null;

  async signIn(): Promise<void> {
    throw new AuthError(
      'auth_not_configured',
      'La autenticación no está configurada. Defina VITE_OIDC_AUTHORITY, '
        + 'VITE_OIDC_CLIENT_ID y VITE_OIDC_REDIRECT_URI.',
    );
  }

  async signInWithToken(token: string): Promise<void> {
    this.token = token.trim() === '' ? null : token.trim();

    if (this.token === null) {
      throw new AuthError('validation_failed', 'El token no puede estar vacío.');
    }
  }

  async signOut(): Promise<void> {
    this.token = null;
  }

  async getAccessToken(): Promise<string | null> {
    return this.token;
  }

  async completeAuthRedirect(_url: string): Promise<boolean> {
    return false;
  }

  async getUserInfo(): Promise<OidcUserInfo | null> {
    return null;
  }
}

export function createAuthClient(env: ImportMetaEnv = import.meta.env): AuthClient {
  const authority = env.VITE_OIDC_AUTHORITY?.trim();
  const clientId = env.VITE_OIDC_CLIENT_ID?.trim();
  const redirectUri = env.VITE_OIDC_REDIRECT_URI?.trim();

  if (authority && clientId && redirectUri) {
    return new OidcAuthClient({ authority, clientId, redirectUri });
  }

  return new UnconfiguredAuthClient();
}

function randomBase64Url(byteCount: number): string {
  const bytes = new Uint8Array(byteCount);
  globalThis.crypto.getRandomValues(bytes);
  return base64Url(bytes);
}

async function sha256Base64Url(value: string): Promise<string> {
  const digest = await globalThis.crypto.subtle.digest(
    'SHA-256',
    new TextEncoder().encode(value),
  );
  return base64Url(new Uint8Array(digest));
}

function base64Url(bytes: Uint8Array): string {
  let binary = '';

  for (const byte of bytes) {
    binary += String.fromCharCode(byte);
  }

  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

async function readTokenResponse(response: Response): Promise<TokenResponse> {
  let payload: TokenResponse;

  try {
    payload = await response.json() as TokenResponse;
  } catch {
    throw new AuthError('token_exchange_failed', 'La respuesta del proveedor no es válida.');
  }

  if (!response.ok || typeof payload.access_token !== 'string' || payload.access_token === '') {
    throw new AuthError(payload.error ?? 'token_exchange_failed', 'No se pudo completar el inicio de sesión.');
  }

  return payload;
}

function validateIdTokenNonce(tokens: TokenResponse, expectedNonce: string): void {
  if (typeof tokens.id_token !== 'string' || tokens.id_token === '') {
    throw new AuthError(
      'auth_id_token_missing',
      'El proveedor no devolvió el token de identidad necesario para validar la sesión.',
    );
  }

  const nonce = readIdTokenNonce(tokens.id_token);

  if (nonce === null) {
    throw new AuthError(
      'auth_id_token_invalid',
      'El token de identidad del proveedor no es válido.',
    );
  }

  if (nonce !== expectedNonce) {
    throw new AuthError(
      'auth_nonce_mismatch',
      'El nonce del inicio de sesión no coincide.',
    );
  }
}

function readIdTokenNonce(idToken: string): string | null {
  const parts = idToken.split('.');

  if (parts.length !== 3) {
    return null;
  }

  const payloadPart = parts[1];
  if (payloadPart === undefined) {
    return null;
  }

  try {
    const payload = JSON.parse(
      new TextDecoder().decode(base64UrlDecode(payloadPart)),
    ) as { nonce?: unknown };

    return typeof payload.nonce === 'string' ? payload.nonce : null;
  } catch {
    return null;
  }
}

function base64UrlDecode(value: string): Uint8Array {
  const padded = value.replace(/-/g, '+').replace(/_/g, '/')
    .padEnd(value.length + ((4 - (value.length % 4)) % 4), '=');
  const binary = atob(padded);

  return Uint8Array.from(binary, (character) => character.charCodeAt(0));
}
