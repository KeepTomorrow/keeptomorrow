-- Whole-number counters shown on the website. No user data or IP addresses.
CREATE TABLE counters (
  name TEXT PRIMARY KEY,
  value INTEGER NOT NULL DEFAULT 0
);
