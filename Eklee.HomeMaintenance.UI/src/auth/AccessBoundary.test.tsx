import { useState } from 'react';
import { act, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import type { IPublicClientApplication } from '@azure/msal-browser';
import { Session } from './session';
import { SessionContext } from './context';
import { AccessBoundary } from './AccessBoundary';
import type { AccessStatus } from '../services/errors';
import { ActivityDialog } from '../components/ActivityForm';
import { RuntimeContext } from '../services/Runtime';
import { MemoryRouter } from 'react-router-dom';
import { ActivityLookup } from '../services/activityLookup';
import { testApi } from '../test/helpers';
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
  it('closes a portaled dialog on access denial while retaining its form values', async () => {
    const session = setup('ready');
    const api = testApi();
    const runtime = { api, lookup: new ActivityLookup(api), revision: 0, changed: vi.fn() };
    render(<SessionContext.Provider value={session}><RuntimeContext.Provider value={runtime}><MemoryRouter><AccessBoundary><ActivityDialog close={vi.fn()} saved={vi.fn()} /></AccessBoundary></MemoryRouter></RuntimeContext.Provider></SessionContext.Provider>);
    await userEvent.type(screen.getByRole('textbox', { name: 'Name' }), 'Retained dialog');
    act(() => session.setStatus('forbidden'));
    await screen.findByRole('heading', { name: 'Access denied (403)' });
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    act(() => session.setStatus('ready'));
    expect(screen.getByRole('textbox', { name: 'Name' })).toHaveValue('Retained dialog');
  });
});