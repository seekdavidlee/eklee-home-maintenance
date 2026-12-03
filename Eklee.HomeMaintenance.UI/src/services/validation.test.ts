import { describe, expect, it } from 'vitest';
import { activityErrors, calendarDate, correctedPage, entryErrors, filterError, positiveId } from './validation';

describe('contract validation', () => {
  it.each(['0', '-1', '01', 'abc', '9007199254740992', undefined])('rejects malformed ID %s', id => expect(positiveId(id)).toBeNull());
  it.each(['12', '2147483648', '9007199254740991'])('accepts safely representable backend ID %s', id => expect(positiveId(id)).toBe(Number(id)));
  it.each(['2026-02-29', '2026-04-31', '0000-01-01', '2026-00-01', '2026-1-01'])('rejects invalid calendar %s', date => expect(calendarDate(date)).toBe(false));
  it.each(['2024-02-29', '2026-11-08', '0001-01-01'])('accepts calendar %s without timezone conversion', date => expect(calendarDate(date)).toBe(true));
  it('enforces trimmed names and optional text limits', () => {
    expect(activityErrors({ name: '   ', description: null })).toHaveProperty('name');
    expect(activityErrors({ name: ` ${'a'.repeat(200)} `, description: null })).toEqual({});
    expect(activityErrors({ name: 'a'.repeat(201), description: 'b'.repeat(2001) })).toHaveProperty('description');
  });
  it('allows retaining but not reassigning an archived activity', () => {
    const body = { activityId: 1, maintenanceDate: '2026-11-08', notes: null };
    const options = [{ id: 1, name: 'Archived', description: null, isArchived: true, schedule: null, nextDueDate: null }];
    expect(entryErrors(body, options, 1)).toEqual({});
    expect(entryErrors(body, options, 2)).toHaveProperty('activityid');
  });
  it('accepts equal inclusive bounds and rejects reversed filters', () => {
    expect(filterError('2026-11-08', '2026-11-08')).toBeNull();
    expect(filterError('2026-11-09', '2026-11-08')).not.toBeNull();
  });
  it('corrects deletion of the final record on the final page', () => {
    expect(correctedPage(2, 20, 20)).toBe(1);
    expect(correctedPage(1, 20, 0)).toBe(1);
  });
});