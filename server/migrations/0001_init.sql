-- One row per locked device. Removing the lock, or 90 days without a check-in, deletes it with its recovery code.
CREATE TABLE devices (
  id TEXT PRIMARY KEY,
  secret_hash TEXT NOT NULL, -- SHA-256 of the device's secret; the secret itself is never stored
  platform TEXT NOT NULL CHECK (platform IN ('android', 'windows')),
  mode TEXT NOT NULL CHECK (mode IN ('trusted', 'waiting')),
  unlock_ready_at INTEGER, -- set while an unlock is requested
  last_check_in INTEGER NOT NULL,
  alerted INTEGER NOT NULL DEFAULT 0, -- 1 once "check-ins stopped" was sent, until the next check-in
  recovery_code TEXT, -- Windows waiting-period locks only, AES-GCM encrypted
  recovery_requested_at INTEGER
);

CREATE INDEX devices_silent ON devices (alerted, last_check_in);

-- Trusted people's addresses. A device has at most one active row. Unconfirmed rows stay for
-- 7 days, also after they're replaced or the lock is removed, so the limits on confirm emails hold.
CREATE TABLE trusted_people (
  id INTEGER PRIMARY KEY,
  device_id TEXT REFERENCES devices (id) ON DELETE SET NULL,
  active INTEGER NOT NULL DEFAULT 1,
  email TEXT NOT NULL,
  mailbox TEXT NOT NULL, -- the address without a +tag (and Gmail's dots), for the per-address limit
  name TEXT, -- the user's first name for the emails, if they chose one
  token TEXT NOT NULL UNIQUE, -- in the confirm and stop links
  created_at INTEGER NOT NULL,
  confirmed_at INTEGER,
  consent TEXT -- what they agreed to when they confirmed
);

CREATE INDEX trusted_people_device ON trusted_people (device_id);
CREATE INDEX trusted_people_mailbox ON trusted_people (mailbox, created_at);

-- Confirm emails sent per day (days since 1970, UTC), for the daily cap. No addresses.
CREATE TABLE confirm_emails (
  day INTEGER PRIMARY KEY,
  count INTEGER NOT NULL
);

-- "Wrongly blocked" reports: only the domain, never who sent it.
CREATE TABLE reports (
  domain TEXT PRIMARY KEY,
  count INTEGER NOT NULL,
  first_at INTEGER NOT NULL,
  last_at INTEGER NOT NULL
);
