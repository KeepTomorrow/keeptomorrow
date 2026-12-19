-- "Protection was off" emails need the trusted person's agreement. Someone who confirmed before these
-- emails existed is asked once, the first time their device reports how long protection was off.
ALTER TABLE trusted_people ADD COLUMN off_alerts INTEGER NOT NULL DEFAULT 0; -- 1 once they agreed
ALTER TABLE trusted_people ADD COLUMN asked_off_alerts INTEGER NOT NULL DEFAULT 0; -- 1 once asked
