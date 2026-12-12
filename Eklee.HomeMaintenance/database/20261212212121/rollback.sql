ALTER TABLE ActivityReminders DROP COLUMN RearmedDueDate;
ALTER TABLE ActivityReminders DROP COLUMN Recurring;

DELETE FROM SchemaMigrations WHERE Version = '20261212212121';