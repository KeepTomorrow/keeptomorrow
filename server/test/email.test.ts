import { env } from "cloudflare:workers";
import { describe, expect, it, vi } from "vitest";
import { send } from "../src/email";
import { mail } from "./helpers";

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
});
