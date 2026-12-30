CREATE TABLE IntegrationKeys (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    IntegrationName TEXT NOT NULL CHECK (length(IntegrationName) BETWEEN 1 AND 200),
    KeyPrefix TEXT NOT NULL CHECK (length(KeyPrefix) = 3),
    KeyDigest BLOB NOT NULL UNIQUE CHECK (length(KeyDigest) = 32),
    CreatedAt TEXT NOT NULL,
    ReadActivities INTEGER NOT NULL CHECK (ReadActivities IN (0, 1)),
    ReadMaintenanceEntries INTEGER NOT NULL CHECK (ReadMaintenanceEntries IN (0, 1)),
    Revoked INTEGER NOT NULL DEFAULT 0 CHECK (Revoked IN (0, 1)),
    CHECK (ReadActivities = 1 OR ReadMaintenanceEntries = 1)
);