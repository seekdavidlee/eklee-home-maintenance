ALTER TABLE ActivityReminders ADD COLUMN Recurring INTEGER NOT NULL DEFAULT 0 CHECK (Recurring IN (0, 1));
ALTER TABLE ActivityReminders ADD COLUMN RearmedDueDate TEXT;

UPDATE ActivityReminders SET Recurring = 1;

WITH LatestCompletions AS (
    SELECT a.Id, a.ScheduleInterval, a.ScheduleUnit,
        (SELECT MaintenanceDate FROM MaintenanceEntries WHERE ActivityId = a.Id
         ORDER BY MaintenanceDate DESC, Id DESC LIMIT 1) AS CompletedOn
    FROM Activities a
    WHERE a.ScheduleInterval IS NOT NULL AND EXISTS (
        SELECT 1 FROM ActivityReminders r WHERE r.ActivityId = a.Id
    )
), DueDates AS (
    SELECT Id, CASE ScheduleUnit
        WHEN 'days' THEN date(CompletedOn, printf('+%d days', ScheduleInterval))
        WHEN 'weeks' THEN date(CompletedOn, printf('+%d days', ScheduleInterval * 7))
        WHEN 'months' THEN date(CompletedOn, printf('+%d months', ScheduleInterval), 'floor')
        WHEN 'years' THEN date(CompletedOn, printf('+%d years', ScheduleInterval), 'floor')
    END AS DueDate
    FROM LatestCompletions
)
UPDATE ActivityReminders AS r
SET RearmedDueDate = due.DueDate
FROM DueDates due
WHERE r.ActivityId = due.Id
    AND due.DueDate > (SELECT MAX(d.DueDate) FROM ReminderDeliveries d WHERE d.ReminderId = r.Id AND d.State = 'Sent');