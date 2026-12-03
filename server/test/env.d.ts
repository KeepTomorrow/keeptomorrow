import type { D1Migration } from "cloudflare:test";
import type { Env as AppEnv } from "../src/env";

declare global {
  namespace Cloudflare {
    interface Env extends AppEnv {
      TEST_MIGRATIONS: D1Migration[];
      TEST_RELEASE_SIGNING_KEY: string;
    }
    interface GlobalProps {
      mainModule: typeof import("../src/index");
    }
  }
}
