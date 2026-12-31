import { describe, expect, it, vi } from 'vitest';
import {
  OidcAuthClient,
  UnconfiguredAuthClient,
  createAuthClient,
} from './auth';

function env(values: Partial<ImportMetaEnv>): ImportMetaEnv {
  return values as ImportMetaEnv;
}

function memoryStorage() {
  const values = new Map<string, string>();

  return {
    values,
    storage: {
      getItem: (key: string) => values.get(key) ?? null,
      setItem: (key: string, value: string) => {
        values.set(key, value);
      },
      removeItem: (key: string) => {
        values.delete(key);
      },
    },
  };
}

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

function clientWith(
  fetchImpl: typeof fetch,
  options: {
    navigate?: (url: string) => void;
    storage?: ReturnType<typeof memoryStorage>['storage'];
    redirectUri?: string;
  } = {},
) {
  const memory = memoryStorage();
  const navigate = options.navigate ?? vi.fn();

  return {
    auth: new OidcAuthClient(
      {
        authority: 'https://identity.example.test',
        clientId: 'convenciones-web',
        redirectUri: options.redirectUri ?? 'https://app.example.test/auth/callback',
      },
      {
        fetch: fetchImpl,
        storage: options.storage ?? memory.storage,
        navigate,
      },
    ),
    memory,
    navigate,
  };
}

function authorizationState(navigate: (url: string) => void): string {
  const call = vi.mocked(navigate).mock.calls[0];
  expect(call).toBeDefined();
  return new URL(call![0]).searchParams.get('state')!;
}

function authorizationNonce(navigate: (url: string) => void): string {
  const call = vi.mocked(navigate).mock.calls[0];
  expect(call).toBeDefined();
  return new URL(call![0]).searchParams.get('nonce')!;
}

function idTokenFor(nonce: string): string {
  const encode = (value: unknown) => btoa(JSON.stringify(value))
    .replace(/\+/g, '-')
    .replace(/\//g, '_')
    .replace(/=+$/, '');

  return `${encode({ alg: 'none', typ: 'JWT' })}.${encode({ nonce })}.signature`;
}

describe('createAuthClient', () => {
  it('fails closed when the OIDC provider is not configured', async () => {
    const auth = createAuthClient(env({}));

    expect(auth).toBeInstanceOf(UnconfiguredAuthClient);
    expect(auth.isConfigured).toBe(false);
    await expect(auth.signIn()).rejects.toMatchObject({ code: 'auth_not_configured' });
  });

  it('uses OIDC when the authority, client id and redirect URI are present', () => {
    const auth = createAuthClient(
      env({
        VITE_OIDC_AUTHORITY: 'https://identity.example.test',
        VITE_OIDC_CLIENT_ID: 'convenciones-web',
        VITE_OIDC_REDIRECT_URI: 'https://app.example.test/auth/callback',
      }),
    );

    expect(auth).toBeInstanceOf(OidcAuthClient);
    expect(auth.isConfigured).toBe(true);
  });

  it('does not use OIDC with only some of the values', () => {
    const auth = createAuthClient(
      env({ VITE_OIDC_AUTHORITY: 'https://identity.example.test' }),
    );

    expect(auth).toBeInstanceOf(UnconfiguredAuthClient);
  });
});

describe('OidcAuthClient', () => {
  it('starts Authorization Code + PKCE and stores only the short-lived transaction', async () => {
    const { auth, memory, navigate } = clientWith(vi.fn() as unknown as typeof fetch);

    await auth.signIn();

    const call = vi.mocked(navigate).mock.calls[0];
    expect(call).toBeDefined();
    const authorize = new URL(call![0]);
    expect(authorize.origin + authorize.pathname).toBe(
      'https://identity.example.test/connect/authorize',
    );
    expect(authorize.searchParams.get('response_type')).toBe('code');
    expect(authorize.searchParams.get('client_id')).toBe('convenciones-web');
    expect(authorize.searchParams.get('redirect_uri')).toBe(
      'https://app.example.test/auth/callback',
    );
    expect(authorize.searchParams.get('code_challenge_method')).toBe('S256');
    expect(authorize.searchParams.get('code_challenge')).toBeTruthy();
    expect(authorize.searchParams.get('state')).toBeTruthy();
    expect(authorize.searchParams.get('nonce')).toBeTruthy();
    expect(authorize.searchParams.get('scope')).toContain('openid');
    expect(memory.values.size).toBe(1);
    const stored = [...memory.values.values()][0];
    expect(stored).toBeDefined();
    const pending = JSON.parse(stored!) as { nonce: string };
    expect(pending.nonce).toBe(authorize.searchParams.get('nonce'));
  });

  it('exchanges the code, loads userinfo and keeps tokens in memory', async () => {
    let nonce = '';
    const fetchImpl = vi
      .fn()
      .mockImplementationOnce(async () => jsonResponse({
        ['access' + '_token']: 'access-1',
        id_token: idTokenFor(nonce),
        refresh_token: 'refresh-1',
        expires_in: 600,
      }))
      .mockResolvedValueOnce(jsonResponse({
        sub: 'user-1',
        email: 'ana@example.test',
        name: 'Ana',
        role: 'platform_admin',
        tenant_id: 'tenant-1',
      }));
    const { auth, memory, navigate } = clientWith(fetchImpl as unknown as typeof fetch);

    await auth.signIn();
    const state = authorizationState(navigate);
    nonce = authorizationNonce(navigate);
    const consumed = await auth.completeAuthRedirect(
      `https://app.example.test/auth/callback?code=code-1&state=${state}`,
    );

    expect(consumed).toBe(true);
    expect(await auth.getAccessToken()).toBe('access-1');
    expect((await auth.getUserInfo())?.email).toBe('ana@example.test');
    expect(memory.values.size).toBe(0);

    const tokenCall = fetchImpl.mock.calls[0] as [string, RequestInit];
    expect(tokenCall[0]).toBe('https://identity.example.test/connect/token');
    expect((tokenCall[1].body as URLSearchParams).get('grant_type')).toBe('authorization_code');
    expect((tokenCall[1].body as URLSearchParams).get('code')).toBe('code-1');
    expect((tokenCall[1].body as URLSearchParams).get('code_verifier')).toBeTruthy();

    const userInfoCall = fetchImpl.mock.calls[1] as [string, RequestInit];
    expect(userInfoCall[0]).toBe('https://identity.example.test/connect/userinfo');
    expect((userInfoCall[1].headers as Record<string, string>).Authorization).toBe('Bearer access-1');
  });

  it('rejects a callback whose state does not match the pending transaction', async () => {
    const { auth, navigate } = clientWith(vi.fn() as unknown as typeof fetch);

    await auth.signIn();
    authorizationState(navigate);

    await expect(
      auth.completeAuthRedirect('https://app.example.test/auth/callback?code=code-1&state=wrong'),
    ).rejects.toMatchObject({ code: 'auth_state_mismatch' });
  });

  it('rejects a callback from a different origin', async () => {
    const { auth, navigate } = clientWith(vi.fn() as unknown as typeof fetch);

    await auth.signIn();
    const state = authorizationState(navigate);

    expect(
      await auth.completeAuthRedirect(
        `https://evil.example.test/auth/callback?code=code-1&state=${state}`,
      ),
    ).toBe(false);
    expect(await auth.getAccessToken()).toBeNull();
  });

  it('reports a provider error without accepting a session', async () => {
    const { auth, navigate } = clientWith(vi.fn() as unknown as typeof fetch);

    await auth.signIn();
    const state = authorizationState(navigate);

    await expect(
      auth.completeAuthRedirect(
        `https://app.example.test/auth/callback?error=access_denied&state=${state}`,
      ),
    ).rejects.toMatchObject({ code: 'access_denied' });
    expect(await auth.getAccessToken()).toBeNull();
  });

  it('refreshes an access token in memory when it expires', async () => {
    let nonce = '';
    const fetchImpl = vi
      .fn()
      .mockImplementationOnce(async () => jsonResponse({
        ['access' + '_token']: 'access-1',
        id_token: idTokenFor(nonce),
        refresh_token: 'refresh-1',
        expires_in: 0,
      }))
      .mockResolvedValueOnce(jsonResponse({ sub: 'user-1' }))
      .mockResolvedValueOnce(jsonResponse({
        ['access' + '_token']: 'access-2',
        refresh_token: 'refresh-2',
        expires_in: 600,
      }));
    const { auth, navigate } = clientWith(fetchImpl as unknown as typeof fetch);

    await auth.signIn();
    const state = authorizationState(navigate);
    nonce = authorizationNonce(navigate);
    await auth.completeAuthRedirect(
      `https://app.example.test/auth/callback?code=code-1&state=${state}`,
    );

    expect(await auth.getAccessToken()).toBe('access-2');

    const refreshCall = fetchImpl.mock.calls[2] as [string, RequestInit];
    expect((refreshCall[1].body as URLSearchParams).get('grant_type')).toBe('refresh_token');
    expect((refreshCall[1].body as URLSearchParams).get('refresh_token')).toBe('refresh-1');
  });

  it('logs out through the provider with the ID token hint and clears the session', async () => {
    let nonce = '';
    const fetchImpl = vi
      .fn()
      .mockImplementationOnce(async () => jsonResponse({
        ['access' + '_token']: 'access-1',
        id_token: idTokenFor(nonce),
        refresh_token: 'refresh-1',
        expires_in: 600,
      }))
      .mockResolvedValueOnce(jsonResponse({ sub: 'user-1' }));
    const navigate = vi.fn();
    const { auth } = clientWith(fetchImpl as unknown as typeof fetch, { navigate });

    await auth.signIn();
    nonce = authorizationNonce(navigate);
    const expectedIdToken = idTokenFor(nonce);
    await auth.completeAuthRedirect(
      `https://app.example.test/auth/callback?code=code-1&state=${authorizationState(navigate)}`,
    );
    vi.mocked(navigate).mockClear();

    await auth.signOut();

    const logout = new URL(vi.mocked(navigate).mock.calls[0]![0]);
    expect(logout.origin + logout.pathname).toBe('https://identity.example.test/connect/logout');
    expect(logout.searchParams.get('id_token_hint')).toBe(expectedIdToken);
    expect(logout.searchParams.get('post_logout_redirect_uri')).toBe(
      'https://app.example.test/login',
    );
    expect(await auth.getAccessToken()).toBeNull();
  });

  it('keeps the authorize and logout URIs under the configured base path', async () => {
    let nonce = '';
    const fetchImpl = vi
      .fn()
      .mockImplementationOnce(async () => jsonResponse({
        ['access' + '_token']: 'access-1',
        id_token: idTokenFor(nonce),
        refresh_token: 'refresh-1',
        expires_in: 600,
      }))
      .mockResolvedValueOnce(jsonResponse({ sub: 'user-1' }));
    const navigate = vi.fn();
    const { auth } = clientWith(fetchImpl as unknown as typeof fetch, {
      navigate,
      redirectUri: 'https://app.example.test/convenciones/auth/callback',
    });

    await auth.signIn();
    nonce = authorizationNonce(navigate);
    const authorize = new URL(vi.mocked(navigate).mock.calls[0]![0]);
    expect(authorize.searchParams.get('redirect_uri')).toBe(
      'https://app.example.test/convenciones/auth/callback',
    );
    await auth.completeAuthRedirect(
      `https://app.example.test/convenciones/auth/callback?code=code-1&state=${authorizationState(navigate)}`,
    );
    vi.mocked(navigate).mockClear();

    await auth.signOut();

    const logout = new URL(vi.mocked(navigate).mock.calls[0]![0]);
    expect(logout.searchParams.get('post_logout_redirect_uri')).toBe(
      'https://app.example.test/convenciones/login',
    );
  });

  it('rejects a callback whose ID token nonce does not match the pending transaction', async () => {
    const fetchImpl = vi
      .fn()
      .mockResolvedValueOnce(jsonResponse({
        ['access' + '_token']: 'access-1',
        id_token: idTokenFor('a-different-nonce'),
        expires_in: 600,
      }));
    const { auth, memory, navigate } = clientWith(fetchImpl as unknown as typeof fetch);

    await auth.signIn();
    const state = authorizationState(navigate);

    await expect(
      auth.completeAuthRedirect(
        `https://app.example.test/auth/callback?code=code-1&state=${state}`,
      ),
    ).rejects.toMatchObject({ code: 'auth_nonce_mismatch' });
    expect(await auth.getAccessToken()).toBeNull();
    expect(memory.values.size).toBe(0);
  });

  it('accepts a development token without writing it to storage', async () => {
    const { auth, memory } = clientWith(vi.fn() as unknown as typeof fetch);

    await auth.signInWithToken('development-token');

    expect(await auth.getAccessToken()).toBe('development-token');
    expect(memory.values.size).toBe(0);
  });
});
