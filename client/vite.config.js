import { resolve } from 'node:path'
import { defineConfig } from 'vite'
import tailwindcss from '@tailwindcss/vite'
import vue from '@vitejs/plugin-vue'

export default defineConfig({
  plugins: [vue(), tailwindcss()],
  resolve: {
    alias: {
      '@': resolve(__dirname, 'src')
    }
  },
  base: './',
  server: {
    host: '0.0.0.0',
    port: 5173
  },
  build: {
    outDir: 'dist',
    assetsDir: 'assets',
    target: 'es2020',
    cssCodeSplit: true,
    sourcemap: false,
    rollupOptions: {
      input: {
        mainMenu: resolve(__dirname, 'index.html'),
        clipboard: resolve(__dirname, 'clipboard.html'),
        trayMenu: resolve(__dirname, 'tray-menu.html'),
        clipboardContextMenu: resolve(__dirname, 'clipboard-context-menu.html')
      }
    }
  }
})
