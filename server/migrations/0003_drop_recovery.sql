-- The Windows recovery-code backup was dropped before any code was stored.
ALTER TABLE devices DROP COLUMN recovery_code;
ALTER TABLE devices DROP COLUMN recovery_requested_at;
