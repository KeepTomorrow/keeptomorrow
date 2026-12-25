-- Language for trusted-person emails and confirm/stop links (defaults to 'en' for existing rows).
ALTER TABLE trusted_people ADD COLUMN locale TEXT NOT NULL DEFAULT 'en';
