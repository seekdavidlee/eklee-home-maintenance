import { defineConfig, loadEnv } from 'vite';
import react from '@vitejs/plugin-react';
import { realpathSync } from 'node:fs';

export default defineConfig(({ mode }) => {
  const root = realpathSync.native(process.cwd());
  const env = loadEnv(mode, root, 'VITE_');
  const target = new URL(env.VITE_API_PROXY_TARGET || 'https://localhost:7200');
  if (target.protocol !== 'https:' || target.username || target.password || target.pathname !== '/' || target.search || target.hash) {
    throw new Error('VITE_API_PROXY_TARGET requires an HTTPS origin without credentials.');
  }
  return {
    root,
    plugins: [react()],
    server: {
      host: true,
      allowedHosts: true,
      strictPort: false,
      proxy: { '/api': { target: target.origin, changeOrigin: true, secure: true } },
    },
    build: {
      rollupOptions: {
        output: {
          manualChunks: {
            identity: ['@azure/msal-browser', '@azure/msal-react'],
            material: ['@mui/material', '@mui/icons-material', '@emotion/react', '@emotion/styled'],
          },
        },
      },
    },
  };
});