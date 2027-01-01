import { defineConfig, loadEnv } from "vite";
import react from "@vitejs/plugin-react";

import { normalizeBasePath } from "./src/lib/basePath";

// Same-origin SPA host for development. In production the build output under `dist/`
// is served by Bplaboral.Web as static assets; no Node process runs in production
// (A-004 rule 1). The dev server only proxies /api to the Bplaboral.Web backend.
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, ".", "VITE_");

  return {
    base: normalizeBasePath(env.VITE_BASE_PATH),
    plugins: [react()],
    server: {
      proxy: {
        "/api": {
          target: "http://127.0.0.1:5080",
          changeOrigin: false,
        },
      },
    },
    build: {
      outDir: "dist",
      sourcemap: true,
    },
  };
});
