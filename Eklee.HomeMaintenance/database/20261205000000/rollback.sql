DROP TABLE JobExecutions;
DROP TABLE ReminderDeliveries;
DROP TABLE ActivityReminders;
DROP TABLE ReminderSmtp;
DELETE FROM SchemaMigrations WHERE Version = '20261205000000';