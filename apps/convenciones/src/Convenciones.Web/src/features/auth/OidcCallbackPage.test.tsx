import { screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { FakeApi, FakeAuth } from '../../test/fakes';
import { renderApp } from '../../test/renderApp';

describe('OidcCallbackPage', () => {
  afterEach(() => {
    window.history.replaceState({}, '', '/');
  });

  it('consumes the code, removes it from the address bar and continues to the application', async () => {
    window.history.replaceState({}, '', '/auth/callback?code=code-1&state=state-1');
    const auth = new FakeAuth({ token: null });
    auth.callbackConsumed = true;

    renderApp({ auth, api: new FakeApi(), route: '/auth/callback' });

    expect(await screen.findByRole('heading', { name: 'Documentos' })).toBeInTheDocument();
    expect(auth.redirectCalls).toHaveLength(1);
    expect(auth.redirectCalls[0]).toContain('code=code-1');
    expect(window.location.search).toBe('');
  });

  it('handles the callback under the configured base path', async () => {
    window.history.replaceState({}, '', '/convenciones/auth/callback?code=code-1&state=state-1');
    const auth = new FakeAuth({ token: null });
    auth.callbackConsumed = true;

    renderApp({
      auth,
      api: new FakeApi(),
      route: '/convenciones/auth/callback',
      basename: '/convenciones',
    });

    expect(await screen.findByRole('heading', { name: 'Documentos' })).toBeInTheDocument();
    expect(window.location.search).toBe('');
  });
});
