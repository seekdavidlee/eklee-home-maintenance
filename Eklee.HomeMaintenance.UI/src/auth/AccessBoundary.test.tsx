import { useState } from 'react';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import type { IPublicClientApplication } from '@azure/msal-browser';
import { Session } from './session';
import { SessionContext } from './context';
import { AccessBoundary } from './AccessBoundary';
import { AccessGate } from './AccessGate';
import { AccessError } from '../services/errors';
import type { AccessStatus } from '../services/errors';
import { ActivityDialog } from '../components/ActivityForm';
import { ActivityReminders } from '../components/ActivityReminders';
import { RuntimeContext } from '../services/Runtime';
import { MemoryRouter } from 'react-router-dom';
import { ActivityLookup } from '../services/activityLookup';
import { TestProviders, testApi } from '../test/helpers';
import { AppRoutes } from '../App';
import { version } from '../../package.json';

function setup(status: AccessStatus) {
  const session = new Session({} as IPublicClientApplication, { clientId: 'test', authority: 'test', redirectUri: 'http://localhost', scope: 'api://test/scope', apiBaseUrl: '/api' });
  session.setStatus(status);
  vi.spyOn(session, 'interact').mockResolvedValue(undefined);
  return session;
}

function Draft() {
  const [value, setValue] = useState('');
  return <input aria-label="Draft" value={value} onChange={event => setValue(event.target.value)} />;
}

describe('shared access boundary', () => {
  it.each(['unauthorized', 'forbidden'] as const)('retains the one-time integration key after a %s list refresh', async status => {
    const session = setup('ready');
    const api = testApi();
    const user = userEvent.setup();
    const key = 'fixture-integration-key';
    api.createIntegrationKey.mockResolvedValue({ key });
    api.listIntegrationKeys.mockResolvedValueOnce({ items: [], page: 1, pageSize: 20, totalCount: 0 })
      .mockImplementationOnce(async () => {
        session.setStatus(status);
        throw new AccessError(status);
      });
    render(<TestProviders api={api} path="/settings/integrations">
      <SessionContext.Provider value={session}>
        <AccessBoundary><AccessGate api={api}><AppRoutes /></AccessGate></AccessBoundary>
      </SessionContext.Provider>
    </TestProviders>);

    await screen.findByText('No integration keys');
    await user.click(screen.getByRole('button', { name: 'Generate key' }));
    const form = within(screen.getByRole('dialog', { name: 'Generate integration key' }));
    await user.type(form.getByRole('textbox', { name: 'Integration name' }), 'Reports');
    await user.click(form.getByRole('checkbox', { name: 'Activities' }));
    await user.click(form.getByRole('button', { name: 'Generate key' }));

    await waitFor(() => expect(session.getSnapshot().status).toBe(status));
    expect(screen.queryByDisplayValue(key)).not.toBeInTheDocument();
    act(() => session.setStatus('ready'));

    const confirmation = within(await screen.findByRole('dialog', { name: 'Integration key generated' }));
    expect(confirmation.getByRole('textbox', { name: 'Integration key' })).toHaveValue(key);
    expect(api.createIntegrationKey).toHaveBeenCalledTimes(1);
  });

  it('shows the app name, centered sign-in action, and version when signed out', async () => {
    const session = setup('signed-out');
    render(<SessionContext.Provider value={session}><AccessBoundary><Draft /></AccessBoundary></SessionContext.Provider>);
    const button = screen.getByRole('button', { name: 'Sign in' });
    expect(screen.getByRole('heading', { name: 'Home Maintenance' })).toBeVisible();
    expect(screen.getByRole('contentinfo')).toHaveTextContent(`Version ${version}`);
    expect(screen.queryByText('Sign in with your Microsoft account.')).not.toBeInTheDocument();
    expect(button.parentElement?.parentElement).toHaveStyle({ justifyContent: 'center', alignItems: 'center' });
    await userEvent.click(button);
    expect(session.interact).toHaveBeenCalledTimes(1);
  });
  it('shows the version when signed in', () => {
    const session = setup('ready');
    render(<SessionContext.Provider value={session}><AccessBoundary><Draft /></AccessBoundary></SessionContext.Provider>);
    expect(screen.getByRole('textbox', { name: 'Draft' })).toBeVisible();
    expect(screen.getByRole('contentinfo')).toHaveTextContent(`Version ${version}`);
  });
  it.each(['signed-out', 'unauthorized', 'forbidden', 'reauthentication', 'auth-error'] as const)('blocks initial private tree for %s', status => {
    const session = setup(status);
    render(<SessionContext.Provider value={session}><AccessBoundary><Draft /></AccessBoundary></SessionContext.Provider>);
    expect(screen.queryByRole('textbox', { name: 'Draft' })).not.toBeInTheDocument();
    expect(session.interact).not.toHaveBeenCalled();
  });
  it('distinguishes 403 and offers explicit account change', async () => {
    const session = setup('forbidden');
    render(<SessionContext.Provider value={session}><AccessBoundary><Draft /></AccessBoundary></SessionContext.Provider>);
    expect(screen.getByRole('heading', { name: 'Access denied (403)' })).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Use another account' }));
    expect(session.interact).toHaveBeenCalledTimes(1);
  });
  it('hides private UI on access failure without discarding a retained draft', async () => {
    const session = setup('ready');
    render(<SessionContext.Provider value={session}><AccessBoundary><Draft /></AccessBoundary></SessionContext.Provider>);
    await userEvent.type(screen.getByRole('textbox', { name: 'Draft' }), 'Retained');
    act(() => session.setStatus('unauthorized'));
    expect(screen.queryByRole('textbox', { name: 'Draft' })).not.toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Authentication rejected (401)' })).toBeInTheDocument();
    act(() => session.setStatus('ready'));
    expect(screen.getByRole('textbox', { name: 'Draft' })).toHaveValue('Retained');
  });
  it('keeps a portaled dialog hidden until access is verified again', async () => {
    const session = setup('ready');
    const api = testApi();
    let rejectLookup!: (reason: Error) => void;
    api.getAccess.mockResolvedValueOnce({ role: 'Admin', status: null })
      .mockImplementationOnce(() => new Promise<never>((_, reject) => { rejectLookup = reject; }));
    const runtime = { api, lookup: new ActivityLookup(api), revision: 0, changed: vi.fn() };
    const user = userEvent.setup();
    render(<SessionContext.Provider value={session}><RuntimeContext.Provider value={runtime}><MemoryRouter><AccessBoundary><AccessGate api={api}><ActivityDialog close={vi.fn()} saved={vi.fn()} /></AccessGate></AccessBoundary></MemoryRouter></RuntimeContext.Provider></SessionContext.Provider>);
    const name = await screen.findByRole('textbox', { name: 'Name' });
    await user.type(name, 'Retained dialog');
    act(() => session.setStatus('forbidden'));
    await screen.findByRole('heading', { name: 'Access denied (403)' });
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    await waitFor(() => expect(name).not.toBeVisible());
    await user.click(screen.getByRole('button', { name: 'Refresh status' }));
    expect(api.getAccess).toHaveBeenCalledTimes(2);
    expect(name).not.toBeVisible();
    await act(async () => rejectLookup(new Error('Unavailable')));
    expect(await screen.findByText('Access status is unavailable. Try again.')).toBeVisible();
    expect(name).not.toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Refresh status' }));
    expect(await screen.findByRole('textbox', { name: 'Name' })).toHaveValue('Retained dialog');
  });
  it('hides the reminder editor until access is verified again and retains the draft', async () => {
    const session = setup('ready');
    const api = testApi();
    const access = { role: 'Admin', status: null } as const;
    let verifyAccess!: (value: typeof access) => void;
    api.getAccess.mockResolvedValueOnce(access)
      .mockImplementationOnce(() => new Promise<typeof access>(resolve => { verifyAccess = resolve; }));
    api.listReminders.mockResolvedValue([]);
    const user = userEvent.setup();
    render(<TestProviders api={api}><SessionContext.Provider value={session}><AccessBoundary><AccessGate api={api}><ActivityReminders activityId={1} paused={false} /></AccessGate></AccessBoundary></SessionContext.Provider></TestProviders>);
    await user.click(await screen.findByRole('button', { name: 'Add reminder' }));
    const days = screen.getByRole('spinbutton', { name: 'Days before due date' });
    await user.clear(days);
    await user.type(days, '3');
    act(() => session.setStatus('forbidden'));
    await waitFor(() => expect(days).not.toBeInTheDocument());

    act(() => session.setStatus('ready'));
    expect(screen.queryByRole('dialog', { name: 'Add reminder' })).not.toBeInTheDocument();
    await act(async () => verifyAccess(access));
    expect(await screen.findByRole('spinbutton', { name: 'Days before due date' })).toHaveValue(3);
  });
  it.each([['/', /^Mark complete/], ['/activities', /^Log completion/], ['/activities/1', /^Log completion/]])('hides the completion dialog on %s after a rejected save and retains the draft', async (path, action) => {
    const session = setup('ready');
    const api = testApi();
    const user = userEvent.setup();
    api.createEntry.mockImplementationOnce(async () => {
      session.setStatus('unauthorized');
      throw new AccessError('unauthorized');
    });
    render(<TestProviders api={api} path={path}><SessionContext.Provider value={session}><AccessBoundary><AppRoutes /></AccessBoundary></SessionContext.Provider></TestProviders>);
    await user.click(await screen.findByRole('button', { name: action }));
    const dialog = within(screen.getByRole('dialog', { name: 'Log completion' }));
    const notes = dialog.getByRole('textbox', { name: /Notes/ });
    await user.type(notes, 'Retained completion');
    await user.click(dialog.getByRole('button', { name: 'Save entry' }));
    const signIn = await screen.findByRole('button', { name: 'Sign in' }, { timeout: 5000 });
    await waitFor(() => expect(notes).not.toBeVisible());
    await user.click(signIn);
    expect(session.interact).toHaveBeenCalledOnce();
    act(() => session.setStatus('ready'));
    expect(await screen.findByRole('textbox', { name: /Notes/ })).toHaveValue('Retained completion');
    expect(api.createEntry).toHaveBeenCalledOnce();
  }, 15000);
  it('hides portaled maintenance history when access is denied', async () => {
    const session = setup('ready');
    const api = testApi();
    render(<TestProviders api={api}><SessionContext.Provider value={session}><AccessBoundary><AppRoutes /></AccessBoundary></SessionContext.Provider></TestProviders>);
    await userEvent.click(await screen.findByRole('button', { name: /View maintenance history/ }));
    const notes = await screen.findByText('Entry notes');
    expect(notes).toBeVisible();
    act(() => session.setStatus('forbidden'));
    await waitFor(() => expect(notes).not.toBeVisible(), { timeout: 5000 });
    expect(await screen.findByRole('button', { name: 'Use another account' }, { timeout: 5000 })).toBeVisible();
  }, 15000);
});