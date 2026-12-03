import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { History } from './History';
import { TestProviders, activity, entry, testApi } from '../test/helpers';

describe('history workflow', () => {
  it('sends inclusive native date filters unchanged and rejects reversed ranges', async () => {
    const api = testApi();
    render(<TestProviders api={api} path="/maintenance-entries"><History /></TestProviders>);
    await screen.findByRole('table');
    fireEvent.change(screen.getByLabelText('From'), { target: { value: '2026-11-08' } });
    fireEvent.change(screen.getByLabelText('To'), { target: { value: '2026-11-08' } });
    await userEvent.click(screen.getByRole('button', { name: 'Apply filters' }));
    await waitFor(() => expect(api.listEntries).toHaveBeenLastCalledWith({ page: 1, pageSize: 20, activityId: undefined, fromDate: '2026-11-08', toDate: '2026-11-08' }, expect.any(AbortSignal)));
    fireEvent.change(screen.getByLabelText('From'), { target: { value: '2026-11-09' } });
    const calls = api.listEntries.mock.calls.length;
    await userEvent.click(screen.getByRole('button', { name: 'Apply filters' }));
    expect(screen.getByText('From must be on or before To.')).toBeInTheDocument();
    expect(api.listEntries).toHaveBeenCalledTimes(calls);
  });
  it('loads all activity pages for filters and marks archived history', async () => {
    const api = testApi();
    api.listActivities.mockImplementation(async query => ({ ...query, totalCount: 101, items: query.page === 1 ? Array.from({ length: 100 }, (_, index) => ({ ...activity, id: index + 1, name: `Activity ${index + 1}` })) : [{ ...activity, id: 101, name: 'Archived later page', isArchived: true }] }));
    api.listEntries.mockResolvedValue({ items: [{ ...entry, activityId: 101 }], page: 1, pageSize: 20, totalCount: 1 });
    render(<TestProviders api={api} path="/maintenance-entries"><History /></TestProviders>);
    expect(await screen.findByRole('link', { name: 'Archived later page' })).toBeInTheDocument();
    expect(screen.getByText('Archived')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('combobox', { name: 'Activity' }));
    await userEvent.type(screen.getByRole('combobox', { name: 'Activity' }), 'Archived later');
    await userEvent.click(screen.getByRole('option', { name: 'Archived later page (archived) (#101)' }));
    await userEvent.click(screen.getByRole('button', { name: 'Apply filters' }));
    await waitFor(() => expect(api.listEntries).toHaveBeenLastCalledWith(expect.objectContaining({ activityId: 101 }), expect.any(AbortSignal)));
    expect(api.getActivity).not.toHaveBeenCalled();
  });
  it('confirms deletion and corrects the now-empty final page', async () => {
    const api = testApi();
    let deleted = false;
    api.deleteEntry.mockImplementation(async () => { deleted = true; });
    api.listEntries.mockImplementation(async query => ({ ...query, items: query.page === 2 && deleted ? [] : [entry], totalCount: deleted ? 20 : 21 }));
    render(<TestProviders api={api} path="/maintenance-entries?page=2"><History /></TestProviders>);
    await userEvent.click(await screen.findByRole('button', { name: 'Delete entry 12' }));
    expect(api.deleteEntry).not.toHaveBeenCalled();
    const dialog = screen.getByRole('dialog', { name: 'Delete maintenance entry?' });
    expect(within(dialog).getByText(/Activity one on 2026-11-08/)).toBeInTheDocument();
    await userEvent.click(within(dialog).getByRole('button', { name: 'Delete entry' }));
    await waitFor(() => expect(api.listEntries).toHaveBeenLastCalledWith(expect.objectContaining({ page: 1 }), expect.any(AbortSignal)));
    expect(api.deleteEntry).toHaveBeenCalledTimes(1);
    await waitFor(() => expect(screen.getByText(/1.20 of 20/)).toBeInTheDocument());
  });
  it('constrains archived activity details without offering new maintenance', async () => {
    const api = testApi();
    render(<TestProviders api={api} path="/activities/1"><History activityId={1} archived /></TestProviders>);
    await screen.findByRole('table');
    expect(api.listEntries).toHaveBeenCalledWith(expect.objectContaining({ activityId: 1 }), expect.any(AbortSignal));
    expect(api.listActivities).not.toHaveBeenCalled();
    expect(screen.queryByRole('combobox', { name: 'Activity' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Record maintenance' })).not.toBeInTheDocument();
  });
});