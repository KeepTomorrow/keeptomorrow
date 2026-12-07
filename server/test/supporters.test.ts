import { describe, expect, it } from "vitest";
import { hmacSha256Hex } from "../src/supporters";
import { call, request } from "./helpers";

const WEBHOOK_SECRET = "whsec_test_secret_keeptomorrow";

async function postWebhook(payload: object, secret = WEBHOOK_SECRET, timestamp = Math.floor(Date.now() / 1000)) {
  const body = JSON.stringify(payload);
  const sig = await hmacSha256Hex(secret, `${timestamp}.${body}`);
  return request("/api/stripe/webhook", {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      "Stripe-Signature": `t=${timestamp},v1=${sig}`,
    },
    body,
  });
}

describe("supporters and stripe webhook", () => {
  it("starts empty", async () => {
    const { status, body } = await call("GET", "/api/supporters");
    expect(status).toBe(200);
    expect(body).toEqual({
      total_cents: 0,
      currency: "eur",
      count: 0,
      supporters: [],
    });
  });

  it("defaults to Anonymous even when Stripe billing name and email are present", async () => {
    const res = await postWebhook({
      type: "checkout.session.completed",
      created: 1733500000,
      data: {
        object: {
          id: "cs_live_anon_1",
          payment_status: "paid",
          amount_total: 1500,
          currency: "eur",
          customer_details: { name: "Private Billing Name", email: "private@example.com" },
          custom_fields: [{ key: "public_name", text: { value: "" } }],
        },
      },
    });
    expect(res.status).toBe(200);

    const { body } = await call("GET", "/api/supporters");
    expect(body).toEqual({
      total_cents: 1500,
      currency: "eur",
      count: 1,
      supporters: [{ name: "Anonymous", amount_cents: 1500, currency: "eur", created_at: 1733500000 }],
    });
  });

  it("records opted-in public display name and deduplicates webhook retries", async () => {
    const payload = {
      type: "checkout.session.completed",
      created: 1733500100,
      data: {
        object: {
          id: "cs_live_named_1",
          payment_status: "paid",
          amount_total: 2500,
          currency: "eur",
          custom_fields: [{ key: "public_supporter_name", text: { value: "  Alex M.  " } }],
        },
      },
    };
    expect((await postWebhook(payload)).status).toBe(200);
    expect((await postWebhook(payload)).status).toBe(200);

    const { body } = await call("GET", "/api/supporters");
    expect(body.count).toBe(1);
    expect(body.total_cents).toBe(2500);
    expect(body.supporters[0].name).toBe("Alex M.");
  });

  it("strips URLs from public names and falls back to Anonymous", async () => {
    const res = await postWebhook({
      type: "checkout.session.completed",
      created: 1733500200,
      data: {
        object: {
          id: "cs_live_spam_1",
          payment_status: "paid",
          amount_total: 500,
          currency: "eur",
          custom_fields: [{ key: "public_name", text: { value: "https://spam.example" } }],
        },
      },
    });
    expect(res.status).toBe(200);
    const { body } = await call("GET", "/api/supporters");
    expect(body.supporters[0].name).toBe("Anonymous");
  });

  it("rejects invalid or expired Stripe signatures", async () => {
    const badSig = await postWebhook({ type: "checkout.session.completed" }, "wrong_secret");
    expect(badSig.status).toBe(400);

    const expired = await postWebhook({ type: "checkout.session.completed" }, WEBHOOK_SECRET, 1000);
    expect(expired.status).toBe(400);
  });
});
