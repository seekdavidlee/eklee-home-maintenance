import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Activities } from './Activities';
import { TestProviders, activity, testApi } from '../test/helpers';
import { ApiError } from '../services/errors';

describe('activities workflow', () => {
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
    expect(within(dialog).getByText(/history will be preserved/)).toBeInTheDocument();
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
    await screen.findByText('No activities found');
    await userEvent.click(screen.getAllByRole('button', { name: 'Create activity' })[0]!);
    const dialog = screen.getByRole('dialog');
    await userEvent.type(within(dialog).getByRole('textbox', { name: 'Name' }), ' New activity ');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Create activity' }));
    await waitFor(() => expect(api.createActivity).toHaveBeenCalledWith({ name: 'New activity', description: null, schedule: null }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  });
});