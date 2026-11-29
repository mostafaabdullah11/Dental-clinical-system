import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// Development only: the SPA and the API share one origin in production through the reverse proxy.
// Here Vite proxies /api and /health to the local API (no CORS needed). The API runs on HTTPS
// (ASP.NET Core development certificate) because the __Host- session and anti-forgery cookies are Secure-only.
// CLINIC_API_URL points the proxy at another local API (e.g. a second instance on another port); development only.
declare const process: { env: Record<string, string | undefined> }; // Node global (no @types/node in this project)
const api = process.env.CLINIC_API_URL ?? 'https://localhost:5081';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      '/api': { target: api, changeOrigin: false, secure: false },
      '/health': { target: api, changeOrigin: false, secure: false },
    },
  },
  build: {
    sourcemap: false,
  },
});
