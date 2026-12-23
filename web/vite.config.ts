import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig({
  plugins: [react()],
  server: { port: 5190, proxy: { '/api': 'http://127.0.0.1:5030' } },
  // Inlined assets become data: URLs, which the API's content security policy blocks.
  build: { assetsInlineLimit: 0 },
})
