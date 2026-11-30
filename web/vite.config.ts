import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

// The browser panel and the desktop host both address the client on loopback; binding to
// 127.0.0.1 keeps the development server off every other interface (02-SYSTEM-ARCHITECTURE §9.5).
export default defineConfig({
  plugins: [react()],
  server: {
    host: "127.0.0.1",
    port: 5173,
    strictPort: true,
    proxy: {
      "/api": { target: "http://127.0.0.1:5099", changeOrigin: false },
      "/health": { target: "http://127.0.0.1:5099", changeOrigin: false },
    },
  },
  build: {
    outDir: "dist",
    sourcemap: false,
    target: "es2022",
  },
});
