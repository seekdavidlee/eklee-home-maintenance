---
name: database-migration-timestamp
description: "Generate a current timestamp for a new SQLite database migration. Use when creating or naming a database migration folder or migration scripts."
---

# Database Migration Timestamp

Before creating a new migration, run the bundled script from the repository root:

```powershell
$Version = & ./.github/skills/database-migration-timestamp/scripts/Get-MigrationTimestamp.ps1
```

The script returns the current UTC time as `yyyyMMddHHmmss` and fails if it is
not later than every existing migration folder. If it fails, check the system
clock and existing versions; do not invent a timestamp or overwrite a migration.
Run the script again immediately before creating each migration.

Use the returned version as the folder name under `Eklee.HomeMaintenance/database`.
Add both `push.sql` and `rollback.sql`, following the migration and rollback
requirements in [the API guide](../../../docs/api.md#persistence-and-structure).
Keep existing migrations unchanged.