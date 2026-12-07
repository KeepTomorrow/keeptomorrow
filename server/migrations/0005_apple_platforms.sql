-- Allow iOS (iPhone/iPad) and macOS devices alongside Android and Windows.
PRAGMA foreign_keys = OFF;

CREATE TABLE devices_new (
  id TEXT PRIMARY KEY,
  secret_hash TEXT NOT NULL,
  platform TEXT NOT NULL CHECK (platform IN ('android', 'windows', 'ios', 'macos')),
  mode TEXT NOT NULL CHECK (mode IN ('trusted', 'waiting')),
  unlock_ready_at INTEGER,
  last_check_in INTEGER NOT NULL,
  alerted INTEGER NOT NULL DEFAULT 0,
  unlock_emails INTEGER NOT NULL DEFAULT 0,
  unlock_emails_day INTEGER
);

INSERT INTO devices_new (id, secret_hash, platform, mode, unlock_ready_at, last_check_in, alerted, unlock_emails, unlock_emails_day)
SELECT id, secret_hash, platform, mode, unlock_ready_at, last_check_in, alerted, unlock_emails, unlock_emails_day
FROM devices;

DROP TABLE devices;
ALTER TABLE devices_new RENAME TO devices;
CREATE INDEX devices_silent ON devices (alerted, last_check_in);

PRAGMA foreign_keys = ON;
