import { describe, expect, it } from "vitest";
import { call, mail, sql } from "./helpers";

describe("feedback", () => {
  it("stores anonymous feedback and forwards it to hello@keeptomorrow.app", async () => {
    const { status, body } = await call("POST", "/api/feedback", {
      kind: "feature",
      message: "Please add a quick dark mode toggle in the Android app.",
      page: "/support",
    });
    expect(status).toBe(200);
    expect(body).toEqual({ ok: true });

    const row = await sql("SELECT kind, message, reply_email, page FROM feedback").first<{
      kind: string;
      message: string;
      reply_email: string | null;
      page: string | null;
    }>();
    expect(row).toEqual({
      kind: "feature",
      message: "Please add a quick dark mode toggle in the Android app.",
      reply_email: null,
      page: "/support",
    });

    expect(mail.sent).toHaveLength(1);
    expect(mail.sent[0].to).toEqual(["hello@keeptomorrow.app"]);
    expect(mail.sent[0].subject).toBe("KeepTomorrow Feature request");
    expect(mail.sent[0].text).toContain("(anonymous)");
  });

  it("accepts an optional reply email", async () => {
    const { status } = await call("POST", "/api/feedback", {
      kind: "bug",
      message: "The upgrade dialog clipped on my small screen.",
      email: "alex@example.com",
    });
    expect(status).toBe(200);
    expect(mail.sent[0].text).toContain("Reply email: alex@example.com");
  });

  it("rejects too-short messages, invalid kinds and bad email addresses", async () => {
    expect((await call("POST", "/api/feedback", { message: "hi" })).status).toBe(400);
    expect((await call("POST", "/api/feedback", { kind: "other", message: "Valid length message" })).status).toBe(400);
    expect((await call("POST", "/api/feedback", { message: "Valid length message", email: "not-an-email" })).status).toBe(400);
  });

  it("quietly drops honeypot bot submissions", async () => {
    const { status } = await call("POST", "/api/feedback", {
      message: "Buy cheap crypto now!",
      website: "https://spam.example",
    });
    expect(status).toBe(200);
    const count = await sql("SELECT COUNT(*) AS c FROM feedback").first<{ c: number }>();
    expect(count?.c).toBe(0);
    expect(mail.sent).toHaveLength(0);
  });
});
