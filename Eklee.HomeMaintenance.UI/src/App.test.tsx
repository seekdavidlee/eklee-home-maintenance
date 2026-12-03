import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { AppRoutes } from './App';
import { TestProviders, testApi } from './test/helpers';
import { ApiError } from './services/errors';

describe('application routes', () => {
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
  it('shows activity editing without a history or completion workflow', async () => {
    const api = testApi();
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    expect(await screen.findByRole('textbox', { name: 'Name' })).toHaveValue('Activity one');
    expect(screen.getByRole('spinbutton', { name: 'Repeat every' })).toBeVisible();
    expect(screen.queryByRole('region', { name: 'Activity log' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Log completion' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Maintenance History' })).not.toBeInTheDocument();
    expect(api.listEntries).not.toHaveBeenCalled();
  });
});