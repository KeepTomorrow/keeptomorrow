import { describe, expect, it } from "vitest";
import { request } from "./helpers";

describe("website", () => {
  it("serves the pages the emails link to without .html", async () => {
    for (const path of ["/confirm", "/stop"]) {
      const response = await request(`${path}?token=${"a".repeat(64)}`);
      expect(response.status, path).toBe(200);
      expect(response.headers.get("Content-Type")).toContain("text/html");
    }
  });

  it("serves the 404 page for unknown pages", async () => {
    const response = await request("/no-such-page");
    expect(response.status).toBe(404);
    expect(await response.text()).toContain("This page doesn't exist");
  });
});
