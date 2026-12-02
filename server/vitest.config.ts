import { cloudflareTest, readD1Migrations } from "@cloudflare/vitest-pool-workers";
import { defineConfig } from "vitest/config";

export default defineConfig(async () => ({
  plugins: [
    cloudflareTest({
      wrangler: { configPath: "./wrangler.jsonc" },
      miniflare: {
        bindings: {
          TEST_MIGRATIONS: await readD1Migrations("./migrations"),
          RESEND_API_KEY: "re_test",
          RECOVERY_KEY: "0123456789abcdef".repeat(4),
          DEV_LOG_EMAIL: "", // tests mock Resend, even with DEV_LOG_EMAIL=1 in a local .dev.vars
        },
      },
    }),
  ],
  test: { setupFiles: ["./test/setup.ts"], fileParallelism: false },
}));
