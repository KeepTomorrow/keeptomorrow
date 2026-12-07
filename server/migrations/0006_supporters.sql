-- Voluntary supporter contributions recorded via Stripe Checkout webhooks.
-- Default is anonymous (display_name IS NULL); emails and billing names are never stored.
CREATE TABLE supporters (
  id TEXT PRIMARY KEY,
  display_name TEXT,
  amount_cents INTEGER NOT NULL CHECK (amount_cents > 0),
  currency TEXT NOT NULL DEFAULT 'eur',
  created_at INTEGER NOT NULL
);

CREATE INDEX idx_supporters_created ON supporters (created_at DESC);
