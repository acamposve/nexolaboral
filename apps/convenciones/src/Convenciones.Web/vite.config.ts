import { defineConfig, loadEnv } from 'vite';
import react from '@vitejs/plugin-react';
import { normalizeBasePath } from './src/lib/basePath';

// The API base URL and the public base path are configured at build time through VITE_API_BASE_URL
// and VITE_BASE_PATH. No secret is read here: only VITE_-prefixed values reach the browser bundle,
// and the bundle is scanned after `build`.
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, '.', 'VITE_');

  return {
    base: normalizeBasePath(env.VITE_BASE_PATH),
    plugins: [react()],
    server: {
      port: 5173,
      strictPort: true,
    },
    preview: {
      port: 4173,
      strictPort: true,
    },
  };
});
