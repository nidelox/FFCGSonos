import { fileURLToPath } from 'node:url'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: [
      { find: '@azure/msal-react', replacement: fileURLToPath(new URL('./msal.ts', import.meta.url)) },
      { find: /^\.\/authConfig$/, replacement: fileURLToPath(new URL('./authConfig.ts', import.meta.url)) },
    ],
  },
})
