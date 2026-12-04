CREATE TABLE AccessRequests (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    TenantId TEXT NOT NULL,
    ObjectId TEXT NOT NULL,
    DisplayName TEXT,
    DisplayAddress TEXT,
    Status TEXT NOT NULL CHECK (Status IN ('Pending', 'Approved', 'Declined', 'Revoked')),
    UNIQUE (TenantId, ObjectId)
);