ALTER TABLE ReminderScheduler DROP COLUMN Unit;
ALTER TABLE ReminderScheduler DROP COLUMN Interval;
DELETE FROM SchemaMigrations WHERE Version = '20261230153124';