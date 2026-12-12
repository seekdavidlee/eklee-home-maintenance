ALTER TABLE ActivityReminders ADD COLUMN Recurring INTEGER NOT NULL DEFAULT 0 CHECK (Recurring IN (0, 1));
ALTER TABLE ActivityReminders ADD COLUMN RearmedDueDate TEXT;

UPDATE ActivityReminders SET Recurring = 1;