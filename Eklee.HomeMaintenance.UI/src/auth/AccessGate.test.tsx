import { act, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import type { IPublicClientApplication } from '@azure/msal-browser';
import { AccessGate } from './AccessGate';
import { AccessBoundary } from './AccessBoundary';
import { SessionContext } from './context';
import { Session } from './session';
import type { AccessStatus } from '../types';
import { TestProviders, testApi } from '../test/helpers';

describe('access requests', () => {
  it('submits once and manually refreshes a declined request without resubmitting', async () => {
    const api = testApi();
    api.getAccess.mockResolvedValueOnce({ role: 'None', status: null })
      .mockResolvedValueOnce({ role: 'None', status: 'Declined' })
      .mockResolvedValueOnce({ role: 'Member', status: 'Approved' });
    const user = userEvent.setup();
    render(<TestProviders api={api}><AccessGate api={api}><p>Private records</p></AccessGate></TestProviders>);
    await user.click(await screen.findByRole('button', { name: 'Request access' }));
    expect(await screen.findByText('Status: Pending')).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Refresh status' }));
    expect(await screen.findByText('Status: Declined')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Request access' })).not.toBeInTheDocument();
    expect(screen.queryByText('Private records')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Refresh status' }));
    expect(await screen.findByText('Private records')).toBeVisible();
    expect(api.requestAccess).toHaveBeenCalledOnce();
    expect(api.getAccess).toHaveBeenCalledTimes(3);
  });

  it('does not expose records when status lookup fails', async () => {
    const api = testApi();
    api.getAccess.mockRejectedValue(new Error('Unavailable'));
    render(<TestProviders api={api}><AccessGate api={api}><p>Private records</p></AccessGate></TestProviders>);
    expect(await screen.findByText('Access status is unavailable. Try again.')).toBeVisible();
    expect(screen.queryByText('Private records')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Request access' })).not.toBeInTheDocument();
  });

  it('hides retained records until a resumed session is revalidated', async () => {
    const api = testApi();
    let finish!: (value: AccessStatus) => void;
    api.getAccess.mockResolvedValueOnce({ role: 'Member', status: 'Approved' })
      .mockImplementationOnce(() => new Promise<AccessStatus>(resolve => { finish = resolve; }));
    const session = new Session({} as IPublicClientApplication, { clientId: 'test', authority: 'test', redirectUri: 'http://localhost', scope: 'api://test/scope', apiBaseUrl: '/api' });
    session.setStatus('ready');
    render(<TestProviders api={api}><SessionContext.Provider value={session}><AccessGate api={api}><p>Private records</p></AccessGate></SessionContext.Provider></TestProviders>);
    expect(await screen.findByText('Private records')).toBeVisible();
    act(() => session.setStatus('unauthorized'));
    act(() => session.setStatus('ready'));
    expect(screen.getByText('Private records')).not.toBeVisible();
    await act(async () => finish({ role: 'Member', status: 'Approved' }));
    expect(screen.getByText('Private records')).toBeVisible();
  });

  it('can refresh revoked access after a protected request is denied', async () => {
    const api = testApi();
    api.getAccess.mockResolvedValueOnce({ role: 'Member', status: 'Approved' })
      .mockResolvedValueOnce({ role: 'None', status: 'Revoked' });
    const session = new Session({} as IPublicClientApplication, { clientId: 'test', authority: 'test', redirectUri: 'http://localhost', scope: 'api://test/scope', apiBaseUrl: '/api' });
    session.setStatus('ready');
    const user = userEvent.setup();
    render(<TestProviders api={api}><SessionContext.Provider value={session}><AccessBoundary><AccessGate api={api}><p>Private records</p></AccessGate></AccessBoundary></SessionContext.Provider></TestProviders>);
    expect(await screen.findByText('Private records')).toBeVisible();
    act(() => session.setStatus('forbidden'));
    await user.click(screen.getByRole('button', { name: 'Refresh status' }));
    expect(await screen.findByText('Status: Revoked')).toBeVisible();
    expect(screen.queryByText('Private records')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Request access' })).toBeVisible();
  });
});