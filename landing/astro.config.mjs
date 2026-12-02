import { defineConfig } from 'astro/config';

// Static landing page for Urbanist. Set `site` once the production domain is known.
export default defineConfig({
  output: 'static',
  server: { port: 4321 },
});
