import { describe, expect, it } from 'vitest';
import { normalizeBasePath, routerBasename } from './basePath';

describe('base path', () => {
  it('normalizes the Vite base path', () => {
    expect(normalizeBasePath(undefined)).toBe('/');
    expect(normalizeBasePath('')).toBe('/');
    expect(normalizeBasePath('/')).toBe('/');
    expect(normalizeBasePath('convenciones')).toBe('/convenciones/');
    expect(normalizeBasePath('/convenciones')).toBe('/convenciones/');
    expect(normalizeBasePath('/convenciones/')).toBe('/convenciones/');
  });

  it('produces the router basename from Vite BASE_URL', () => {
    expect(routerBasename('/')).toBe('/');
    expect(routerBasename('/convenciones/')).toBe('/convenciones');
    expect(routerBasename('/convenciones')).toBe('/convenciones');
  });
});
