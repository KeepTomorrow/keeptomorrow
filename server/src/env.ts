export interface Env {
  DB: D1Database;
  LISTS: R2Bucket;
  ASSETS: Fetcher;
  SITE_URL: string;
  WINDOWS_RELEASE_PUBLIC_KEY: string;
  EMAIL_FROM: string;
  RESEND_API_KEY: string; // secret
  DEV_LOG_EMAIL?: string; // "1" only in server/.dev.vars: wrangler dev logs emails instead of sending them
}
