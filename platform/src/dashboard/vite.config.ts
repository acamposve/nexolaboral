import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// The shell is served under /dashboard/ (Caddy strips the prefix before the nginx container in
// stage). API calls use absolute /v1, /health and /version paths so they stay same-origin.
export default defineConfig({
  base: "/dashboard/",
  plugins: [react()],
  server: {
    proxy: {
      "/v1": "http://127.0.0.1:5080",
      "/health": "http://127.0.0.1:5080",
      "/version": "http://127.0.0.1:5080",
    },
  },
  build: {
    outDir: "dist",
    sourcemap: true,
  },
});
