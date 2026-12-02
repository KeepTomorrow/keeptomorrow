-- Unlock emails sent per device on one day (days since 1970, UTC), so asking for an unlock and
-- cancelling over and over can't flood the trusted person.
ALTER TABLE devices ADD COLUMN unlock_emails INTEGER NOT NULL DEFAULT 0;
ALTER TABLE devices ADD COLUMN unlock_emails_day INTEGER;
