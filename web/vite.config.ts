import path from 'node:path'
import react from '@vitejs/plugin-react'
import { loadEnv } from 'vite'
import { defineConfig } from 'vitest/config'

// https://vite.dev/config/
export default defineConfig(({ command, mode, isSsrBuild }) => {
  // The API address is baked into the bundle, so a production build refuses to fall back
  // to localhost or cleartext. (The SSR build is scripts/web/render-probe.py, never shipped.)
  if (command === 'build' && mode === 'production' && !isSsrBuild) {
    const url = loadEnv(mode, import.meta.dirname, 'VITE_').VITE_API_URL
    if (!url?.startsWith('https://')) {
      throw new Error('Production builds need VITE_API_URL=https://<api host>/api')
    }
  }

  return {
    plugins: [react()],
    resolve: {
      alias: {
        '@': path.resolve(import.meta.dirname, './src'),
      },
    },
    test: {
      setupFiles: ['./src/test/setup.ts'],
    },
  }
})
