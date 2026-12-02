import { applyD1Migrations, reset } from "cloudflare:test";
import { env } from "cloudflare:workers";
import { afterEach, beforeEach, vi } from "vitest";
import { mail } from "./helpers";

beforeEach(async () => {
  await reset();
  await applyD1Migrations(env.DB, env.TEST_MIGRATIONS);
  mail.sent = [];
  mail.failing = false;
  // Resend's HTTP API. Nothing else may be fetched.
  vi.spyOn(globalThis, "fetch").mockImplementation(async (input, init) => {
    if (String(input) !== "https://api.resend.com/emails") throw new Error(`Unexpected fetch: ${input}`);
    if (new Headers(init?.headers).get("Authorization") !== "Bearer re_test") return new Response("{}", { status: 401 });
    if (mail.failing) return new Response("{}", { status: 500 });
    mail.sent.push(JSON.parse(String(init?.body)));
    return Response.json({ id: "test" });
  });
});

afterEach(() => {
  vi.restoreAllMocks();
});
