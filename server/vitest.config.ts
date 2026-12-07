import { cloudflareTest, readD1Migrations } from "@cloudflare/vitest-pool-workers";
import { generateKeyPairSync } from "node:crypto";
import { defineConfig } from "vitest/config";

const releaseKey = generateKeyPairSync("ed25519");

export default defineConfig(async () => ({
  plugins: [
    cloudflareTest({
      wrangler: { configPath: "./wrangler.jsonc" },
      miniflare: {
        bindings: {
          WINDOWS_RELEASE_PUBLIC_KEY: Buffer.from(releaseKey.publicKey.export({ format: "jwk" }).x!, "base64url").toString("base64"),
          TEST_RELEASE_SIGNING_KEY: releaseKey.privateKey.export({ format: "der", type: "pkcs8" }).toString("base64"),
          TEST_MIGRATIONS: await readD1Migrations("./migrations"),
          RESEND_API_KEY: "re_test",
          STRIPE_WEBHOOK_SECRET: "whsec_test_secret_keeptomorrow",
          DEV_LOG_EMAIL: "", // tests mock Resend, even with DEV_LOG_EMAIL=1 in a local .dev.vars
        },
      },
    }),
  ],
  test: { setupFiles: ["./test/setup.ts"], fileParallelism: false },
}));
