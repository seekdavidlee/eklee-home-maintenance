CREATE TABLE ReminderSmtp (
    Id INTEGER PRIMARY KEY CHECK (Id = 1),
    Username TEXT NOT NULL,
    Sender TEXT NOT NULL,
    Recipient TEXT NOT NULL,
    ProtectedSecret BLOB NOT NULL,
    Port INTEGER NOT NULL DEFAULT 587 CHECK (Port BETWEEN 1 AND 65535),
    Server TEXT NOT NULL DEFAULT ''
);

CREATE TABLE ActivityReminders (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    ActivityId INTEGER NOT NULL REFERENCES Activities(Id) ON DELETE CASCADE,
    DaysBefore INTEGER NOT NULL CHECK (DaysBefore >= 0),
    LocalHour INTEGER NOT NULL CHECK (LocalHour BETWEEN 0 AND 23),
    TimeZone TEXT NOT NULL CHECK (TimeZone IN ('America/New_York', 'America/Chicago', 'America/Los_Angeles'))
);

CREATE INDEX IX_ActivityReminders_ActivityId ON ActivityReminders(ActivityId);

CREATE TABLE ReminderDeliveries (
    ReminderId INTEGER NOT NULL REFERENCES ActivityReminders(Id) ON DELETE CASCADE,
    DueDate TEXT NOT NULL,
    Attempt INTEGER NOT NULL,
    AttemptHour TEXT NOT NULL,
    State TEXT NOT NULL,
    PRIMARY KEY (ReminderId, DueDate)
);

CREATE TABLE JobExecutions (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL,
    Trigger TEXT NOT NULL,
    StartedAt TEXT NOT NULL,
    FinishedAt TEXT,
    Status TEXT NOT NULL,
    Outcome TEXT
);