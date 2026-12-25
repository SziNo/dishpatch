import vue from "@vitejs/plugin-vue";
import vuetify from "vite-plugin-vuetify";
import { defineConfig } from "vitest/config";

const proxy = { "/api": { target: "http://localhost:8080", ws: true } };

/**
 * What CloudFront will send. "npm run preview" sends it too, so the browser tests run under it.
 * connect-src names the identity provider: here Keycloak, on AWS Cognito's two addresses.
 */
const contentSecurityPolicy = [
  "default-src 'none'",
  "script-src 'self'",
  "style-src 'self'",
  "img-src 'self'",
  "connect-src 'self' http://localhost:8180",
  "base-uri 'none'",
  "form-action 'none'",
  "frame-ancestors 'none'",
].join("; ");

export default defineConfig({
  plugins: [vue(), vuetify()],
  build: {
    // A small file inside another one would be a data: URL, which a strict CSP refuses.
    assetsInlineLimit: 0,
  },
  server: {
    port: 5173,
    strictPort: true, // the identity provider knows this address only
    proxy,
  },
  preview: {
    port: 5173,
    strictPort: true,
    proxy,
    headers: { "Content-Security-Policy": contentSecurityPolicy },
  },
  test: {
    environment: "happy-dom",
    include: ["src/**/*.test.ts"],
    restoreMocks: true,
    server: { deps: { inline: ["vuetify"] } }, // it imports CSS files
  },
});
