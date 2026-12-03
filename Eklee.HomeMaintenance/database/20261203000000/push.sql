CREATE TABLE Equipment (
    Id INTEGER PRIMARY KEY,
    Name TEXT NOT NULL,
    SerialNumber TEXT,
    ManufacturerName TEXT,
    WarrantyDate TEXT,
    WarrantyDetails TEXT,
    PurchaseDate TEXT,
    Notes TEXT CHECK (length(Notes) <= 300)
);
CREATE TABLE Activities (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL CHECK(length(trim(Name)) BETWEEN 1 AND 200),
    Description TEXT CHECK(Description IS NULL OR length(Description) <= 2000),
    IsArchived INTEGER NOT NULL DEFAULT 0 CHECK(IsArchived IN (0, 1)),
    ScheduleInterval INTEGER,
    ScheduleUnit TEXT,
    FirstDueDate TEXT,
    EquipmentId INTEGER REFERENCES Equipment(Id),
    CHECK ((ScheduleInterval IS NULL AND ScheduleUnit IS NULL AND FirstDueDate IS NULL)
        OR (ScheduleInterval IS NOT NULL AND ScheduleInterval BETWEEN 1 AND 999
            AND ScheduleUnit IS NOT NULL AND ScheduleUnit IN ('days', 'weeks', 'months', 'years')
            AND FirstDueDate IS NOT NULL AND length(FirstDueDate) = 10))
);
CREATE TABLE MaintenanceEntries (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    ActivityId INTEGER NOT NULL REFERENCES Activities(Id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    MaintenanceDate TEXT NOT NULL CHECK(length(MaintenanceDate) = 10),
    Notes TEXT CHECK(Notes IS NULL OR length(Notes) <= 4000)
);
CREATE INDEX IX_MaintenanceEntries_Activity_Date_Id
    ON MaintenanceEntries(ActivityId, MaintenanceDate DESC, Id DESC);
CREATE INDEX IX_MaintenanceEntries_Date_Id
    ON MaintenanceEntries(MaintenanceDate DESC, Id DESC);
CREATE INDEX IX_Activities_Archived_Id ON Activities(IsArchived, Id);