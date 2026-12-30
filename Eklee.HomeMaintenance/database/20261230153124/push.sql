ALTER TABLE ReminderScheduler ADD COLUMN Interval INTEGER NOT NULL DEFAULT 5
    CHECK (typeof(Interval) = 'integer' AND Interval BETWEEN 1 AND 720);
ALTER TABLE ReminderScheduler ADD COLUMN Unit TEXT NOT NULL DEFAULT 'minutes'
    CHECK (Unit = 'minutes' OR (Unit = 'hours' AND Interval <= 12));