import { fireEvent, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { AppRoutes } from './App';
import { activity, TestProviders, testApi } from './test/helpers';
import { ApiError } from './services/errors';
import { localToday } from './services/validation';
import { AccessGate } from './auth/AccessGate';

describe('application routes', () => {
  it('only exposes Users navigation and route to the Admin', async () => {
    const api = testApi();
    api.getAccess.mockResolvedValue({ role: 'Member', status: 'Approved' });
    render(<TestProviders api={api} path="/users"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Users' })).not.toBeInTheDocument();
    expect(api.listAccessRequests).not.toHaveBeenCalled();
  });
  it('shows the Users route and navigation to the Admin', async () => {
    const api = testApi();
    render(<TestProviders api={api} path="/users"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('heading', { name: 'Users' })).toBeVisible();
    expect(screen.getByRole('link', { name: 'Users' })).toBeVisible();
    expect(api.listAccessRequests).toHaveBeenCalled();
  });
  it.each(['/missing', '/activities/not-an-id', '/maintenance-entries', '/maintenance-entries/new', '/maintenance-entries/12'])('rejects %s without requesting private records', path => {
    const api = testApi();
    render(<TestProviders api={api} path={path}><AppRoutes /></TestProviders>);
    expect(screen.getByRole('heading', { name: 'Page not found' })).toBeInTheDocument();
    expect(api.getActivity).not.toHaveBeenCalled();
    expect(api.getEntry).not.toHaveBeenCalled();
    expect(api.listEntries).not.toHaveBeenCalled();
    expect(screen.queryByRole('link', { name: 'Maintenance History' })).not.toBeInTheDocument();
  });
  it('shows missing activity and retry instead of an empty editor', async () => {
    const api = testApi();
    api.getActivity.mockRejectedValue(new ApiError(404, 'This record no longer exists.'));
    render(<TestProviders api={api} path="/activities/12"><AppRoutes /></TestProviders>);
    expect(await screen.findByText('This record no longer exists.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Save activity' })).not.toBeInTheDocument();
  });
  it('logs a completion and refreshes the next due date without opening history', async () => {
    const api = testApi();
    const user = userEvent.setup();
    const scheduledActivity = { ...activity, schedule: { interval: 1, unit: 'months', firstDueDate: '2026-11-01' }, nextDueDate: '2026-11-01' };
    api.getActivity.mockResolvedValueOnce(scheduledActivity).mockResolvedValue({ ...scheduledActivity, nextDueDate: '2026-12-08' });
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    expect(await screen.findByRole('textbox', { name: 'Name' })).toHaveValue('Activity one');
    expect(screen.getByRole('spinbutton', { name: 'Repeat every' })).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Log completion' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Log completion' }));
    expect(dialog.getByRole('textbox', { name: 'Activity' })).toHaveValue('Activity one');
    const date = dialog.getByLabelText(/Completion date/);
    expect(date).toHaveValue(localToday());
    fireEvent.change(date, { target: { value: '2026-11-08' } });
    await user.click(dialog.getByRole('button', { name: 'Save entry' }));
    expect(await screen.findByText('2026-12-08')).toBeVisible();
    expect(api.createEntry).toHaveBeenCalledExactlyOnceWith({ activityId: 1, maintenanceDate: '2026-11-08', notes: null });
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Activity log' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Maintenance History' })).not.toBeInTheDocument();
    expect(api.listEntries).not.toHaveBeenCalled();
  });
  it('can cancel completion without writing an entry or leaving the activity', async () => {
    const api = testApi();
    const user = userEvent.setup();
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    await user.click(await screen.findByRole('button', { name: 'Log completion' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Activity one' })).toBeVisible();
    expect(api.createEntry).not.toHaveBeenCalled();
  });
  it('does not offer completion for archived activities', async () => {
    const api = testApi();
    api.getActivity.mockResolvedValue({ ...activity, isArchived: true });
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    expect(await screen.findByText('Archived')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Log completion' })).not.toBeInTheDocument();
  });
});