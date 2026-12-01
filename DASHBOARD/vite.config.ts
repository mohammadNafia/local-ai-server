import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import { fileURLToPath } from 'node:url';

const server = 'http://127.0.0.1:47800';
const proxy = Object.fromEntries(['/api', '/v1', '/openapi', '/swagger'].map((p) => [p, { target: server, changeOrigin: true }]));

export default defineConfig({
  base: '/',
  plugins: [react()],
  server: { port: 5173, proxy },
  build: {
    outDir: '../BACKEND/src/Api/wwwroot',
    emptyOutDir: true,
    rollupOptions: {
      input: { index: fileURLToPath(new URL('./index.html', import.meta.url)), admin: fileURLToPath(new URL('./admin.html', import.meta.url)) },
    },
  },
  test: { environment: 'node' },
} as any);
