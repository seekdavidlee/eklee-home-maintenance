import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { AppRoutes } from '../App';
import { ApiError } from '../services/errors';
import { activity, entry, TestProviders, testApi } from '../test/helpers';

describe('upcoming maintenance dashboard', () => {
  it('shows date icons with tooltips and calendar-day counts', async () => {
    const api = testApi();
    const today = new Date();
    const calendarDay = Date.UTC(today.getFullYear(), today.getMonth(), today.getDate());
    const dateAtOffset = (days: number) => new Date(calendarDay + days * 86400000).toISOString().slice(0, 10);
    const records = [
      { ...activity, id: 1, name: 'Overdue', nextDueDate: dateAtOffset(-1) },
      { ...activity, id: 2, name: 'Today', nextDueDate: dateAtOffset(0) },
      { ...activity, id: 3, name: 'Future', nextDueDate: dateAtOffset(2) },
      { ...activity, id: 4, name: 'Unscheduled', nextDueDate: null },
    ];
    api.listActivities.mockResolvedValue({ items: records, page: 1, pageSize: 100, totalCount: records.length });
    api.listEntries.mockImplementation(async query => ({ ...query, items: [entry], totalCount: 1 }));
    render(<TestProviders api={api}><AppRoutes /></TestProviders>);
    expect(await screen.findByText(/1 day overdue/)).toBeVisible();
    expect(screen.getByText(/0 days, due today/)).toBeVisible();
    expect(screen.getByText(/2 days left/)).toBeVisible();
    expect(screen.getByText('Not scheduled')).toBeVisible();
    await screen.findAllByRole('img', { name: 'Last completed' });
    const user = userEvent.setup();
    const dueIcon = screen.getAllByRole('img', { name: 'Next due' })[0];
    const completedIcon = screen.getAllByRole('img', { name: 'Last completed' })[0];
    if (!dueIcon || !completedIcon) throw new Error('Date icons not found');
    await user.hover(dueIcon);
    expect(await screen.findByRole('tooltip', { name: 'Next due' })).toBeVisible();
    await user.unhover(dueIcon);
    await user.hover(completedIcon);
    expect(await screen.findByRole('tooltip', { name: 'Last completed' })).toBeVisible();
  });

  it('sorts all active activities across API pages and reveals five more without pagination', async () => {
    const api = testApi();
    const records = Array.from({ length: 102 }, (_, index) => ({
      ...activity, id: index + 1, name: `Activity ${index + 1}`,
      nextDueDate: index === 0 ? null : index === 100 ? '2026-01-01' : '2027-01-01',
      isArchived: index === 101,
    }));
    api.listActivities.mockImplementation(async query => {
      const matching = records.filter(record => query.includeArchived || !record.isArchived);
      return { items: matching.slice((query.page - 1) * query.pageSize, query.page * query.pageSize),
        ...query, totalCount: matching.length };
    });
    api.listEntries.mockImplementation(async query => ({ ...query, items: [], totalCount: 0 }));
    render(<TestProviders api={api}><AppRoutes /></TestProviders>);
    expect(await screen.findByRole('heading', { name: 'Upcoming maintenance' })).toBeVisible();
    await screen.findByRole('link', { name: 'Activity 101' });
    const activityLinks = () => within(screen.getByRole('main')).getAllByRole('link').map(link => link.textContent);
    expect(activityLinks()).toEqual(['Activity 101', ...Array.from({ length: 9 }, (_, index) => `Activity ${index + 2}`)]);
    expect(api.listActivities).toHaveBeenCalledWith({ page: 2, pageSize: 100, includeArchived: false }, expect.any(AbortSignal));
    expect(screen.queryByRole('button', { name: /page/i })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Show more' }));
    expect(activityLinks()).toEqual(['Activity 101', ...Array.from({ length: 14 }, (_, index) => `Activity ${index + 2}`)]);
    expect(screen.queryByRole('link', { name: 'Activity 102' })).not.toBeInTheDocument();
  });

  it('loads one active activity without paging through archived activities', async () => {
    const api = testApi();
    const records = [activity, ...Array.from({ length: 10000 }, (_, index) => ({
      ...activity, id: index + 2, isArchived: true,
    }))];
    api.listActivities.mockImplementation(async query => {
      const matching = records.filter(record => query.includeArchived || !record.isArchived);
      return { ...query, items: matching.slice((query.page - 1) * query.pageSize, query.page * query.pageSize), totalCount: matching.length };
    });
    render(<TestProviders api={api}><AppRoutes /></TestProviders>);
    expect(await screen.findByRole('link', { name: activity.name })).toBeVisible();
    expect(api.listActivities).toHaveBeenCalledTimes(1);
    expect(api.listActivities).toHaveBeenCalledWith({ page: 1, pageSize: 100, includeArchived: false }, expect.any(AbortSignal));
  });

  it('places unscheduled activities last and hides show more after the remaining items', async () => {
    const api = testApi();
    const records = Array.from({ length: 12 }, (_, index) => ({ ...activity, id: index + 1,
      name: `Task ${index + 1}`, nextDueDate: index === 0 ? null : '2027-01-01' }));
    api.listActivities.mockResolvedValue({ items: records, page: 1, pageSize: 100, totalCount: records.length });
    api.listEntries.mockImplementation(async query => ({ ...query, items: [], totalCount: 0 }));
    render(<TestProviders api={api}><AppRoutes /></TestProviders>);
    await screen.findByRole('link', { name: 'Task 2' });
    expect(screen.queryByRole('link', { name: 'Task 1' })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Show more' }));
    expect(within(screen.getByRole('main')).getAllByRole('link').at(-1)).toHaveTextContent('Task 1');
    expect(screen.queryByRole('button', { name: 'Show more' })).not.toBeInTheDocument();
  });

  it('preserves loaded completion dates and only fetches newly revealed tiles', async () => {
    const api = testApi();
    const records = Array.from({ length: 12 }, (_, index) => ({ ...activity, id: index + 1,
      name: `Task ${index + 1}`, nextDueDate: '2027-01-01' }));
    api.listActivities.mockResolvedValue({ items: records, page: 1, pageSize: 100, totalCount: records.length });
    api.listEntries.mockImplementation(async query => query.activityId && query.activityId > 10
      ? new Promise<never>(() => {})
      : { ...query, items: [entry], totalCount: 1 });
    render(<TestProviders api={api}><AppRoutes /></TestProviders>);
    expect(await screen.findAllByText('Sunday, Nov 8, 2026')).toHaveLength(10);
    await userEvent.click(screen.getByRole('button', { name: 'Show more' }));
    expect(screen.getAllByText('Sunday, Nov 8, 2026')).toHaveLength(10);
    await waitFor(() => expect(api.listEntries).toHaveBeenCalledTimes(12));
    for (let activityId = 1; activityId <= 12; activityId++) {
      expect(api.listEntries.mock.calls.filter(([query]) => query.activityId === activityId)).toHaveLength(1);
    }
  });

  it('redirects an empty successful load to Activities and opens creation', async () => {
    const api = testApi();
    api.listActivities.mockImplementation(async query => ({ ...query, items: [], totalCount: 0 }));
    render(<TestProviders api={api}><AppRoutes /></TestProviders>);
    const dialog = await screen.findByRole('dialog', { name: 'Create activity' });
    expect(dialog).toBeVisible();
    await userEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }));
    expect(screen.getByRole('heading', { name: 'Activities' })).toBeVisible();
  });

  it('shows a load failure without redirecting and retries', async () => {
    const api = testApi();
    api.listActivities.mockRejectedValueOnce(new ApiError(503, 'Unavailable.'));
    render(<TestProviders api={api}><AppRoutes /></TestProviders>);
    expect(await screen.findByText('Unavailable.')).toBeVisible();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByRole('link', { name: 'Activity one' })).toBeVisible();
  });

  it('shows the latest completion, opens full history, and refreshes after marking complete', async () => {
    const api = testApi();
    let completed = false;
    api.listActivities.mockImplementation(async query => ({ ...query, items: [{ ...activity,
      nextDueDate: completed ? '2027-02-08' : '2027-01-08' }], totalCount: 1 }));
    api.listEntries.mockImplementation(async query => ({ ...query, items: [{ ...entry,
      maintenanceDate: completed ? '2027-01-08' : '2026-11-08' }], totalCount: 21 }));
    api.createEntry.mockImplementation(async () => { completed = true; return entry; });
    render(<TestProviders api={api}><AppRoutes /></TestProviders>);
    expect(await screen.findByText('Sunday, Nov 8, 2026')).toHaveAttribute('datetime', '2026-11-08');
    expect(screen.getByText('Friday, Jan 8, 2027')).toHaveAttribute('datetime', '2027-01-08');
    await userEvent.click(screen.getByRole('button', { name: 'View maintenance history for Activity one' }));
    const history = within(screen.getByRole('dialog', { name: 'Maintenance history for Activity one' }));
    expect(await history.findByText('Entry notes')).toBeVisible();
    await userEvent.click(history.getByRole('button', { name: 'Go to next page' }));
    await waitFor(() => expect(api.listEntries).toHaveBeenCalledWith({ activityId: 1, page: 2, pageSize: 20 }, expect.any(AbortSignal)));
    await userEvent.click(history.getByRole('button', { name: 'Close' }));
    await userEvent.click(screen.getByRole('button', { name: 'Mark complete for Activity one' }));
    const completion = within(screen.getByRole('dialog', { name: 'Log completion' }));
    fireEvent.change(completion.getByLabelText(/Completion date/), { target: { value: '2027-01-08' } });
    await userEvent.click(completion.getByRole('button', { name: 'Save entry' }));
    expect(await screen.findByText('Monday, Feb 8, 2027')).toHaveAttribute('datetime', '2027-02-08');
    expect(await screen.findByText('Friday, Jan 8, 2027')).toHaveAttribute('datetime', '2027-01-08');
    expect(api.createEntry).toHaveBeenCalledWith({ activityId: 1, maintenanceDate: '2027-01-08', notes: null });
    expect(api.listActivities).toHaveBeenCalledTimes(2);
    expect(api.listActivities).toHaveBeenLastCalledWith({ page: 1, pageSize: 100, includeArchived: false }, expect.any(AbortSignal));
  });

  it('omits completion dates when history is empty and reports history lookup failures', async () => {
    const api = testApi();
    api.listEntries.mockRejectedValueOnce(new ApiError(503, 'History unavailable.'))
      .mockImplementation(async query => ({ ...query, items: [], totalCount: 0 }));
    render(<TestProviders api={api}><AppRoutes /></TestProviders>);
    expect(await screen.findByText('History unavailable.')).toBeVisible();
    await userEvent.click(screen.getByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(api.listEntries).toHaveBeenCalledTimes(2));
    expect(screen.queryByText(/Last completed/)).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'View maintenance history for Activity one' }));
    expect(await screen.findByText('No maintenance recorded')).toBeVisible();
  });
});