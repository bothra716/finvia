import react from "@vitejs/plugin-react";
import { defineConfig, normalizePath, type Plugin } from "vite";

function ad20OutputInventory(): Plugin {
  let root: string;
  let standaloneStylesheet = false;
  const stylesheet = "src/styles.css";
  const asSource = (id: string) => {
    const path = normalizePath(id);
    return path.startsWith(root) ? path.slice(root.length) : path;
  };

  return {
    name: "finvia-ad20-output-inventory",
    apply: "build",
    enforce: "post",
    configResolved(config) {
      root = `${normalizePath(config.root).replace(/\/$/, "")}/`;
    },
    transform: {
      order: "pre",
      handler(source, id) {
        if (asSource(id) === stylesheet) {
          // M1 classifies this stylesheet as first-party and self-contained.
          if (/@import\b|url\s*\(|\\/i.test(source)) this.error("Unclassified dependency or asset in the M1 stylesheet.");
          standaloneStylesheet = true;
        }
      },
    },
    generateBundle: {
      order: "post",
      async handler(_, bundle) {
        const cssOutputs = new Set<string>();
        for (const file of Object.values(bundle)) {
          if (file.type !== "chunk" || !file.viteMetadata?.importedCss.size) continue;
          const styles = file.moduleIds.map(asSource).filter((id) => /\.(?:css|scss|sass|less|styl|stylus|sss)(?:\?|$)/i.test(id));
          if (!standaloneStylesheet || styles.length !== 1 || styles[0] !== stylesheet) {
            this.error(`Unclassified stylesheet provenance for ${file.fileName}.`);
          }
          for (const name of file.viteMetadata.importedCss) cssOutputs.add(name);
        }

        const files = [];
        for (const name of Object.keys(bundle).sort()) {
          const file = bundle[name]!;
          let kind: string;
          let sources: string[];
          if (file.type === "chunk") {
            kind = "javascript";
            sources = file.moduleIds.map(asSource).sort();
          } else if (name === "index.html" && file.originalFileNames.map(asSource).join() === "index.html") {
            kind = "html";
            sources = ["index.html"];
          } else if (cssOutputs.has(name) && name.endsWith(".css")) {
            kind = "stylesheet";
            sources = [stylesheet];
          } else if (name === ".vite/npm-licences.json") {
            kind = "licence-index";
            sources = [];
          } else {
            this.error(`Unclassified Vite output ${name}.`);
          }
          const content = file.type === "chunk" ? file.code : file.source;
          const bytes = typeof content === "string" ? new TextEncoder().encode(content) : Uint8Array.from(content);
          const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", bytes));
          const sha256 = Array.from(digest, (value) => value.toString(16).padStart(2, "0")).join("");
          files.push({ name, kind, sources, sha256 });
        }
        this.emitFile({ type: "asset", fileName: ".vite/finvia-outputs.json", source: JSON.stringify({ version: 1, files }) });
      },
    },
  };
}

// The browser panel and the desktop host both address the client on loopback; binding to
// 127.0.0.1 keeps the development server off every other interface (02-SYSTEM-ARCHITECTURE §9.5).
export default defineConfig({
  plugins: [react(), ad20OutputInventory()],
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
    license: { fileName: ".vite/npm-licences.json" },
    sourcemap: false,
    target: "es2022",
  },
});
