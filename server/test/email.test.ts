import { env } from "cloudflare:workers";
import { describe, expect, it, vi } from "vitest";
import { confirmEmail, send } from "../src/email";
import { call, mail } from "./helpers";

const message = { subject: "Test", text: `Hi,\n\nhttps://keeptomorrow.app/confirm?token=${"a".repeat(64)}` };

describe("sending email", () => {
  it("goes through Resend without DEV_LOG_EMAIL, as on the real server", async () => {
    expect(await send({ ...env, DEV_LOG_EMAIL: undefined }, "sam@example.com", message)).toBe(true);
    expect(mail.sent).toMatchObject([{ to: ["sam@example.com"], subject: "Test", text: message.text }]);
  });

  it("only logs it for local testing when DEV_LOG_EMAIL is 1", async () => {
    const log = vi.spyOn(console, "log").mockImplementation(() => {});
    expect(await send({ ...env, DEV_LOG_EMAIL: "1" }, "sam@example.com", message)).toBe(true);
    expect(mail.sent).toHaveLength(0);
    expect(log).toHaveBeenCalledWith(`Email to sam@example.com: Test\n\n${message.text}`);
  });

  it("supports ios and macos device registration and platform wording", async () => {
    for (const [platform, label] of [
      ["ios", "iPhone or iPad"],
      ["macos", "Mac"],
    ] as const) {
      const res = await call("POST", "/api/devices", { platform, mode: "trusted" });
      expect(res.status, platform).toBe(201);
      expect(confirmEmail(env, "a".repeat(64), platform).text).toContain(label);
    }
  });
});
