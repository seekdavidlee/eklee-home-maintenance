CREATE TABLE ReminderScheduler (
    Id INTEGER PRIMARY KEY CHECK (Id = 1),
    Enabled INTEGER NOT NULL CHECK (Enabled IN (0, 1))
);