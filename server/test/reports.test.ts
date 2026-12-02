import { describe, expect, it } from "vitest";
import { call, request, sql } from "./helpers";

describe("reports", () => {
  it("counts reports per domain, with the first and last time", async () => {
    expect(await call("POST", "/api/report", { domain: "example.com" })).toEqual({ status: 200, body: { ok: true } });
    await call("POST", "/api/report", { domain: "example.com" });
    await call("POST", "/api/report", { domain: "shop.example.org" });
    const rows = (await sql("SELECT * FROM reports ORDER BY domain").all()).results;
    expect(rows).toMatchObject([
      { domain: "example.com", count: 2 },
      { domain: "shop.example.org", count: 1 },
    ]);
    expect(rows[0].last_at).toBeGreaterThanOrEqual(rows[0].first_at as number);
  });

  it("keeps only the domain, never who sent it", async () => {
    await request("/api/report", {
      method: "POST",
      headers: { "CF-Connecting-IP": "203.0.113.7", "User-Agent": "Phone/1.0" },
      body: JSON.stringify({ domain: "example.com" }),
    });
    const columns = (await sql("SELECT name FROM pragma_table_info('reports')").all()).results.map((c) => c.name);
    expect(columns).toEqual(["domain", "count", "first_at", "last_at"]);
    expect(JSON.stringify(await sql("SELECT * FROM reports").all())).not.toMatch(/203\.0\.113\.7|Phone/);
  });

  it("accepts plain domain names", async () => {
    for (const domain of ["example.com", "a.b.example.co.uk", "1password.com", "my_host.example.org", "xn--bcher-kva.example"]) {
      expect((await call("POST", "/api/report", { domain })).status, domain).toBe(200);
    }
  });

  it("rejects anything that isn't a plain lowercase domain name", async () => {
    const bad = [
      "Example.com",
      "https://example.com",
      "example.com/path",
      "example.com:443",
      "user@example.com",
      "192.168.0.1",
      "[::1]",
      "::1",
      "localhost",
      ".example.com",
      "example.com.",
      "exa mple.com",
      "-example.com",
      "example-.com",
      "example.c",
      "example.123",
      `${"a".repeat(64)}.com`,
      `${"a.".repeat(126)}com`,
      "",
      42,
      null,
    ];
    for (const domain of bad) {
      expect((await call("POST", "/api/report", { domain })).body, String(domain)).toEqual({ error: "invalid domain" });
    }
    expect((await call("POST", "/api/report", {})).status).toBe(400);
    expect(await sql("SELECT count(*) AS n FROM reports").first("n")).toBe(0);
  });

  it("rejects bodies that aren't a small JSON object", async () => {
    expect((await request("/api/report", { method: "POST", body: "{" })).status).toBe(400);
    expect((await call("POST", "/api/report", ["example.com"])).status).toBe(400);
    expect((await call("POST", "/api/report", { domain: "example.com", pad: "x".repeat(5000) })).status).toBe(413);
  });

  it("stops reading a body after 4 KB", async () => {
    const endless = new ReadableStream({ pull: (controller) => controller.enqueue(new Uint8Array(1024).fill(32)) });
    const response = await request("/api/report", { method: "POST", body: endless, duplex: "half" } as RequestInit);
    expect(response.status).toBe(413);
  });
});
