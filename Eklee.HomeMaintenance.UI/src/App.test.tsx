import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { AppRoutes } from './App';
import { activity, TestProviders, testApi } from './test/helpers';
import { ApiError } from './services/errors';
import { safeReturn } from './services/validation';

describe('application routes', () => {
  it.each(['/missing', '/activities/not-an-id', '/maintenance-entries/0'])('rejects %s without requesting private records', async path => {
    const api = testApi();
    render(<TestProviders api={api} path={path}><AppRoutes /></TestProviders>);
    expect(screen.getByRole('heading', { name: 'Page not found' })).toBeInTheDocument();
    expect(api.getActivity).not.toHaveBeenCalled();
    expect(api.getEntry).not.toHaveBeenCalled();
  });
  it('shows missing record and retry instead of an empty editor', async () => {
    const api = testApi();
    api.getEntry.mockRejectedValue(new ApiError(404, 'This record no longer exists.'));
    render(<TestProviders api={api} path="/maintenance-entries/12"><AppRoutes /></TestProviders>);
    expect(await screen.findByText('This record no longer exists.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Save entry' })).not.toBeInTheDocument();
  });
  it('loads entry editor and preserves the history return location', async () => {
    const api = testApi();
    render(<TestProviders api={api} path="/maintenance-entries/12?returnTo=%2Fmaintenance-entries%3Fpage%3D2"><AppRoutes /></TestProviders>);
    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Notes (optional)' })).toHaveValue('Entry notes'));
    expect(screen.getByRole('link', { name: 'Back to maintenance history' })).toHaveAttribute('href', '/maintenance-entries?page=2');
  });
  it('logs a completion under its activity and displays the refreshed due date', async () => {
    const api = testApi();
    const scheduled = { ...activity, schedule: { interval: 3, unit: 'months' as const, firstDueDate: '2027-03-01' } };
    api.getActivity.mockResolvedValue({ ...scheduled, nextDueDate: '2027-03-01' });
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    const log = await screen.findByRole('region', { name: 'Activity log' });
    await userEvent.click(within(log).getAllByRole('link', { name: 'Log completion' })[0]!);
    expect(await screen.findByRole('textbox', { name: 'Activity' })).toHaveAttribute('readonly');
    fireEvent.change(screen.getByLabelText(/^Completion date/), { target: { value: '2027-03-15' } });
    api.getActivity.mockResolvedValue({ ...scheduled, nextDueDate: '2027-06-15' });
    await userEvent.click(screen.getByRole('button', { name: 'Save entry' }));
    expect(api.createEntry).toHaveBeenCalledWith({ activityId: 1, maintenanceDate: '2027-03-15', notes: null });
    expect(await screen.findByText('2027-06-15')).toBeInTheDocument();
  });
  it('preserves an activity draft when a history entry is deleted', async () => {
    const api = testApi();
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    const name = await screen.findByRole('textbox', { name: 'Name' });
    await userEvent.clear(name);
    await userEvent.type(name, 'Unsaved change');
    await userEvent.click(await screen.findByRole('button', { name: 'Delete entry 12' }));
    const callsBeforeDeletion = api.getActivity.mock.calls.length;
    const dialog = screen.getByRole('dialog', { name: 'Delete maintenance entry?' });
    await userEvent.click(within(dialog).getByRole('button', { name: 'Delete entry' }));
    await waitFor(() => expect(api.getActivity.mock.calls.length).toBeGreaterThan(callsBeforeDeletion));
    expect(screen.getByRole('textbox', { name: 'Name' })).toHaveValue('Unsaved change');
  });
  it.each(['https://evil.test', '//evil.test', '/maintenance-entries/12', '/activities/1\\evil'])('rejects untrusted return %s', value => expect(safeReturn(value)).toBe('/maintenance-entries'));
});