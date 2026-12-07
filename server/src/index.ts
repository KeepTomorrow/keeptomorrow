import { cron } from "./cron";
import { authenticate, checkIn, event, register, remove, setMode, status, type Device } from "./devices";
import type { Env } from "./env";
import { submitFeedback } from "./feedback";
import { download, files } from "./files";
import { HttpError, json, readJson, type Body } from "./http";
import { report } from "./reports";
import { stats } from "./stats";
import { listSupporters, stripeWebhook } from "./supporters";
import { confirm, setTrusted, stop } from "./trusted";
import { windowsDownload } from "./windows-download";

// Public endpoints, by "METHOD path".
const publicRoutes: Record<string, (env: Env, body: Body) => Promise<Response>> = {
  "GET /api/stats": stats,
  "GET /api/supporters": listSupporters,
  "POST /api/devices": register,
  "POST /api/feedback": submitFeedback,
  "POST /api/report": report,
  "POST /api/trusted/confirm": confirm,
  "POST /api/trusted/stop": stop,
};

// Endpoints under /api/devices/:id, by "METHOD rest-of-path". They need the device's secret.
const deviceRoutes: Record<string, (env: Env, device: Device, body: Body) => Promise<Response>> = {
  "GET ": status,
  "PATCH ": setMode,
  "DELETE ": remove,
  "POST /check-in": checkIn,
  "POST /events": event,
  "PUT /trusted": setTrusted,
};

async function api(request: Request, env: Env, path: string) {
  if (request.method === "POST" && path === "/api/stripe/webhook") return stripeWebhook(request, env);
  const handler = publicRoutes[`${request.method} ${path}`];
  if (handler) return handler(env, await readJson(request));
  const [, id, rest = ""] = path.match(/^\/api\/devices\/([^/]+)(\/.*)?$/) ?? [];
  const deviceHandler = id && deviceRoutes[`${request.method} ${rest}`];
  if (!deviceHandler) throw new HttpError(404, "not found");
  return deviceHandler(env, await authenticate(request, env, id), await readJson(request));
}

export default {
  async fetch(request, env) {
    const path = new URL(request.url).pathname;
    if (path.startsWith("/lists/") || path.startsWith("/app/") || path.startsWith("/windows/")) return files(request, env, path);
    if (path === "/download") return download(request, env);
    if (path === "/download/windows") return windowsDownload(request, env, "windows");
    if (path === "/download/phone-setup") return windowsDownload(request, env, "phone-setup");
    if (!path.startsWith("/api/")) return env.ASSETS.fetch(request);
    try {
      return await api(request, env, path);
    } catch (error) {
      if (error instanceof HttpError) return json({ error: error.message, ...error.extra }, error.status);
      console.error(error);
      return json({ error: "server error" }, 500);
    }
  },

  async scheduled(_controller, env) {
    await cron(env);
  },
} satisfies ExportedHandler<Env>;
