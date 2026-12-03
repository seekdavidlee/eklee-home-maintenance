import type { Activity, ActivityRequest, EntryRequest } from '../types';

export function safeReturn(value: string | null): string {
  return value && /^\/(maintenance-entries|activities\/[1-9]\d*)(\?[^#\\]*)?$/.test(value) ? value : '/maintenance-entries';
}

export function positiveId(value: string | undefined): number | null {
  if (!value || !/^[1-9]\d*$/.test(value)) return null;
  const id = Number(value);
  return Number.isSafeInteger(id) && id <= 2147483647 ? id : null;
}

export function calendarDate(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) return false;
  const [year, month, day] = value.split('-').map(Number);
  if (!year || !month || !day || month > 12) return false;
  const leap = year % 4 === 0 && (year % 100 !== 0 || year % 400 === 0);
  const days = [31, leap ? 29 : 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];
  return day <= days[month - 1]!;
}

export function localToday(): string {
  const date = new Date();
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
}

export function activityErrors(body: ActivityRequest): Record<string, string> {
  const errors: Record<string, string> = {};
  if (!body.name.trim()) errors.name = 'A nonblank name is required.';
  else if (body.name.trim().length > 200) errors.name = 'Use at most 200 characters after trimming.';
  if ((body.description?.length || 0) > 2000) errors.description = 'Use at most 2000 characters.';
  if (body.schedule) {
    if (!Number.isInteger(body.schedule.interval) || body.schedule.interval < 1 || body.schedule.interval > 999) {
      errors['schedule.interval'] = 'Enter a whole number from 1 to 999.';
    }
    if (!calendarDate(body.schedule.firstDueDate)) errors['schedule.firstduedate'] = 'Enter a valid calendar date.';
  }
  return errors;
}

export function entryErrors(body: EntryRequest, options: Activity[], originalActivityId?: number): Record<string, string> {
  const errors: Record<string, string> = {};
  const activity = options.find(option => option.id === body.activityId);
  if (!Number.isInteger(body.activityId) || body.activityId <= 0 || !activity || (activity.isArchived && activity.id !== originalActivityId)) {
    errors.activityid = 'Choose an active activity.';
  }
  if (!calendarDate(body.maintenanceDate)) errors.maintenancedate = 'Enter a valid yyyy-MM-dd calendar date.';
  if ((body.notes?.length || 0) > 4000) errors.notes = 'Use at most 4000 characters.';
  return errors;
}

export function filterError(from: string, to: string): string | null {
  if ((from && !calendarDate(from)) || (to && !calendarDate(to))) return 'Enter valid calendar dates.';
  if (from && to && from > to) return 'From must be on or before To.';
  return null;
}

export function correctedPage(page: number, pageSize: number, totalCount: number): number {
  return Math.min(page, Math.max(1, Math.ceil(totalCount / pageSize)));
}