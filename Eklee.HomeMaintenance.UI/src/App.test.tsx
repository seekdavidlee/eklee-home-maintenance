import { render, screen, waitFor } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { AppRoutes } from './App';
import { TestProviders, testApi } from './test/helpers';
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
  it.each(['https://evil.test', '//evil.test', '/maintenance-entries/12', '/activities/1\\evil'])('rejects untrusted return %s', value => expect(safeReturn(value)).toBe('/maintenance-entries'));
});