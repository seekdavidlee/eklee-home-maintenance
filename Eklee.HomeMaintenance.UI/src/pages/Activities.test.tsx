import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Activities } from './Activities';
import { TestProviders, activity, entry, testApi } from '../test/helpers';
import { ApiError } from '../services/errors';
import { localToday } from '../services/validation';

describe('activities workflow', () => {
  it('only offers history for activities with entries and opens their history in a dialog', async () => {
    const api = testApi();
    const otherActivity = { ...activity, id: 2, name: 'No history' };
    api.listActivities.mockResolvedValue({ items: [activity, otherActivity], page: 1, pageSize: 20, totalCount: 2 });
    api.listEntries.mockImplementation(async query => ({ items: query.activityId === 1 ? [entry] : [], ...query, totalCount: query.activityId === 1 ? 1 : 0 }));
    render(<TestProviders api={api}><Activities /></TestProviders>);
    const trigger = await screen.findByRole('button', { name: 'View maintenance history for Activity one' });
    expect(screen.queryByRole('button', { name: 'View maintenance history for No history' })).not.toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    await userEvent.click(trigger);
    const dialog = within(screen.getByRole('dialog', { name: 'Maintenance history for Activity one' }));
    expect(await dialog.findByText('2026-11-08')).toBeVisible();
    expect(dialog.getByText('Entry notes')).toBeVisible();
    expect(api.listEntries).toHaveBeenCalledWith({ activityId: 1, page: 1, pageSize: 20 }, expect.any(AbortSignal));
    await userEvent.click(dialog.getByRole('button', { name: 'Close' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(trigger).toHaveFocus();
  });
  it('hides the history button when there are no entries', async () => {
    const api = testApi();
    api.listEntries.mockImplementation(async query => ({ items: [], ...query, totalCount: 0 }));
    render(<TestProviders api={api}><Activities /></TestProviders>);
    await screen.findByRole('link', { name: 'Activity one' });
    await waitFor(() => expect(api.listEntries).toHaveBeenCalledWith({ activityId: 1, page: 1, pageSize: 1 }, expect.any(AbortSignal)));
    expect(screen.queryByRole('button', { name: /View maintenance history/ })).not.toBeInTheDocument();
  });
  it('paginates history for an archived activity and retries a failed page', async () => {
    const api = testApi();
    api.listActivities.mockResolvedValue({ items: [{ ...activity, isArchived: true }], page: 1, pageSize: 20, totalCount: 1 });
    api.listEntries.mockImplementation(async query => ({ items: [{ ...entry, notes: query.page === 2 ? 'Older entry' : 'Latest entry' }], ...query, totalCount: 21 }));
    render(<TestProviders api={api}><Activities /></TestProviders>);
    await userEvent.click(await screen.findByRole('button', { name: 'View maintenance history for Activity one' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Maintenance history for Activity one' }));
    expect(await dialog.findByText('Latest entry')).toBeVisible();
    api.listEntries.mockRejectedValueOnce(new ApiError(503, 'History unavailable.'));
    await userEvent.click(dialog.getByRole('button', { name: 'Go to next page' }));
    expect(await dialog.findByText('History unavailable.')).toBeVisible();
    await userEvent.click(dialog.getByRole('button', { name: 'Retry' }));
    expect(await dialog.findByText('Older entry')).toBeVisible();
    expect(api.listEntries).toHaveBeenLastCalledWith({ activityId: 1, page: 2, pageSize: 20 }, expect.any(AbortSignal));
  });
  it('keeps history hidden on availability errors and allows retry', async () => {
    const api = testApi();
    api.listEntries.mockRejectedValueOnce(new ApiError(503, 'History unavailable.'));
    render(<TestProviders api={api}><Activities /></TestProviders>);
    expect(await screen.findByText('History unavailable.')).toBeVisible();
    expect(screen.queryByRole('button', { name: /View maintenance history/ })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByRole('button', { name: 'View maintenance history for Activity one' })).toBeVisible();
  });
  it('logs a dated completion with notes and shows history without scheduling a log-only activity', async () => {
    const api = testApi();
    api.listEntries.mockResolvedValueOnce({ items: [], page: 1, pageSize: 1, totalCount: 0 });
    render(<TestProviders api={api}><Activities /></TestProviders>);
    await userEvent.click(await screen.findByRole('button', { name: 'Log completion for Activity one' }));
    expect(screen.queryByRole('button', { name: /View maintenance history/ })).not.toBeInTheDocument();
    const form = within(screen.getByRole('dialog', { name: 'Log completion' }));
    fireEvent.change(form.getByLabelText(/Completion date/), { target: { value: entry.maintenanceDate } });
    fireEvent.change(form.getByRole('textbox', { name: /Notes/ }), { target: { value: entry.notes } });
    await userEvent.click(form.getByRole('button', { name: 'Save entry' }));
    const history = await screen.findByRole('button', { name: 'View maintenance history for Activity one' });
    expect(api.createEntry).toHaveBeenCalledExactlyOnceWith({ activityId: 1, maintenanceDate: entry.maintenanceDate, notes: entry.notes });
    const row = within(screen.getByRole('row', { name: /Activity one/ }));
    expect(row.queryByText('Overdue')).not.toBeInTheDocument();
    expect(row.queryByText(entry.maintenanceDate)).not.toBeInTheDocument();
    await userEvent.click(history);
    const log = within(screen.getByRole('dialog', { name: 'Maintenance history for Activity one' }));
    expect(await log.findByText(entry.maintenanceDate)).toBeVisible();
    expect(log.getByText(entry.notes)).toBeVisible();
  });
  it('logs a completion for the selected active activity and refreshes the list', async () => {
    const api = testApi();
    const scheduled = { ...activity, nextDueDate: '2026-11-01' };
    api.listActivities.mockResolvedValueOnce({ items: [scheduled], page: 1, pageSize: 20, totalCount: 1 })
      .mockResolvedValue({ items: [{ ...scheduled, nextDueDate: '2026-12-08' }], page: 1, pageSize: 20, totalCount: 1 });
    render(<TestProviders api={api}><Activities /></TestProviders>);
    await userEvent.click(await screen.findByRole('button', { name: 'Log completion for Activity one' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Log completion' }));
    expect(dialog.getByRole('textbox', { name: 'Activity' })).toHaveValue('Activity one');
    expect(dialog.getByLabelText(/Completion date/)).toHaveValue(localToday());
    fireEvent.change(dialog.getByLabelText(/Completion date/), { target: { value: '2026-11-08' } });
    await userEvent.click(dialog.getByRole('button', { name: 'Save entry' }));
    expect(await screen.findByText('2026-12-08')).toBeVisible();
    expect(api.createEntry).toHaveBeenCalledExactlyOnceWith({ activityId: 1, maintenanceDate: '2026-11-08', notes: null });
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });
  it('does not offer completion for archived activities', async () => {
    const api = testApi();
    api.listActivities.mockImplementation(async query => ({ items: [{ ...activity, isArchived: true }], ...query, totalCount: 1 }));
    render(<TestProviders api={api}><Activities /></TestProviders>);
    expect(await screen.findByText('Archived')).toBeVisible();
    expect(screen.queryByRole('button', { name: /Log completion/ })).not.toBeInTheDocument();
  });
  it('loads real paginated values and supports include-archived', async () => {
    const api = testApi();
    api.listActivities.mockImplementation(async query => ({ items: [activity], ...query, totalCount: 21 }));
    render(<TestProviders api={api}><Activities /></TestProviders>);
    expect(await screen.findByRole('link', { name: 'Activity one' })).toHaveAttribute('href', '/activities/1');
    await userEvent.click(screen.getByRole('button', { name: 'Go to next page' }));
    await waitFor(() => expect(api.listActivities).toHaveBeenLastCalledWith({ page: 2, pageSize: 20, includeArchived: false }, expect.any(AbortSignal)));
    await userEvent.click(screen.getByRole('switch', { name: 'Include archived' }));
    await waitFor(() => expect(api.listActivities).toHaveBeenLastCalledWith({ page: 1, pageSize: 20, includeArchived: true }, expect.any(AbortSignal)));
  });
  it('confirms archive, refreshes, and never deletes activities', async () => {
    const api = testApi();
    api.listActivities.mockImplementation(async query => ({ items: [activity], ...query, totalCount: 1 }));
    render(<TestProviders api={api}><Activities /></TestProviders>);
    await userEvent.click(await screen.findByRole('button', { name: 'Archive Activity one' }));
    expect(api.archiveActivity).not.toHaveBeenCalled();
    const dialog = screen.getByRole('dialog', { name: 'Archive activity' });
    expect(within(dialog).getByText(/This cannot be restored/)).toBeInTheDocument();
    await userEvent.click(within(dialog).getByRole('button', { name: 'Archive activity' }));
    await waitFor(() => expect(api.archiveActivity).toHaveBeenCalledWith(1));
    await waitFor(() => expect(api.listActivities).toHaveBeenCalledTimes(2));
    expect(screen.queryByRole('button', { name: /Delete activity/ })).not.toBeInTheDocument();
  });
  it('retains confirmation on failure and restores focus when canceled', async () => {
    const api = testApi();
    api.archiveActivity.mockRejectedValue(new ApiError(503, 'Service temporarily unavailable.'));
    api.listActivities.mockImplementation(async query => ({ items: [activity], ...query, totalCount: 1 }));
    render(<TestProviders api={api}><Activities /></TestProviders>);
    const trigger = await screen.findByRole('button', { name: 'Archive Activity one' });
    await userEvent.click(trigger);
    await userEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Archive activity' }));
    expect(await screen.findByText('Service temporarily unavailable.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    await waitFor(() => expect(trigger).toHaveFocus());
  });
  it('creates through the shared dialog and refreshes the list', async () => {
    const api = testApi();
    api.listActivities.mockImplementation(async query => ({ items: [], ...query, totalCount: 0 }));
    render(<TestProviders api={api}><Activities /></TestProviders>);
    const dialog = await screen.findByRole('dialog', { name: 'Create activity' });
    await userEvent.type(within(dialog).getByRole('textbox', { name: 'Name' }), ' New activity ');
    fireEvent.change(within(dialog).getByLabelText(/^First due date/), { target: { value: '2027-03-01' } });
    await userEvent.click(within(dialog).getByRole('button', { name: 'Create activity' }));
    await waitFor(() => expect(api.createActivity).toHaveBeenCalledWith({ name: 'New activity', description: null, schedule: { interval: 1, unit: 'months', firstDueDate: '2027-03-01' }, equipmentId: null }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  });
  it('lets the initial empty-state dialog be dismissed and reopened', async () => {
    const api = testApi();
    api.listActivities.mockImplementation(async query => ({ items: [], ...query, totalCount: 0 }));
    render(<TestProviders api={api}><Activities /></TestProviders>);
    const dialog = await screen.findByRole('dialog', { name: 'Create activity' });
    await userEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.getByText('No activities found')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Create activity' }));
    expect(screen.getByRole('dialog', { name: 'Create activity' })).toBeInTheDocument();
  });
  it('does not open the create dialog after archiving the last activity', async () => {
    const api = testApi();
    api.listActivities.mockResolvedValueOnce({ items: [activity], page: 1, pageSize: 20, totalCount: 1 })
      .mockResolvedValue({ items: [], page: 1, pageSize: 20, totalCount: 0 });
    render(<TestProviders api={api}><Activities /></TestProviders>);
    await userEvent.click(await screen.findByRole('button', { name: 'Archive Activity one' }));
    await userEvent.click(within(screen.getByRole('dialog', { name: 'Archive activity' })).getByRole('button', { name: 'Archive activity' }));
    expect(await screen.findByText('No activities found')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });
  it('does not open the create dialog on loading errors or populated lists', async () => {
    const api = testApi();
    api.listActivities.mockRejectedValueOnce(new ApiError(503, 'Unavailable.'));
    render(<TestProviders api={api}><Activities /></TestProviders>);
    expect(await screen.findByText('Unavailable.')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByRole('link', { name: 'Activity one' })).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });
});