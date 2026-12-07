-- Voluntary user feedback and feature requests submitted from keeptomorrow.app.
-- Reply email is optional (NULL by default); IP addresses are never stored.
CREATE TABLE feedback (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  kind TEXT NOT NULL CHECK (kind IN ('feedback', 'feature', 'bug', 'site')),
  message TEXT NOT NULL,
  reply_email TEXT,
  page TEXT,
  created_at INTEGER NOT NULL
);

CREATE INDEX idx_feedback_created ON feedback (created_at DESC);
