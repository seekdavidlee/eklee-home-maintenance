import { InteractionRequiredAuthError } from '@azure/msal-browser';
import type { IPublicClientApplication } from '@azure/msal-browser';
import { describe, expect, it, vi } from 'vitest';
import { Session } from './session';

export const config = { clientId: 'test', authority: 'https://login.microsoftonline.com/test', redirectUri: 'http://localhost:5173', scope: 'api://test/maintenance', apiBaseUrl: '/api' };

function identity() {
  const account = { homeAccountId: 'test' };
  const methods = {
    initialize: vi.fn().mockResolvedValue(undefined),
    handleRedirectPromise: vi.fn().mockResolvedValue({ account }),
    getActiveAccount: vi.fn().mockReturnValue(account),
    getAllAccounts: vi.fn().mockReturnValue([]),
    setActiveAccount: vi.fn(),
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: 'test-access' }),
    loginRedirect: vi.fn().mockReturnValue(new Promise(() => {})),
    logoutRedirect: vi.fn().mockReturnValue(new Promise(() => {})),
  };
  const session = new Session(methods as unknown as IPublicClientApplication, config);
  return { methods, session };
}

describe('session coordination', () => {
  it('initializes then handles redirect before choosing the account', async () => {
    const { methods, session } = identity();
    await session.initialize();
    expect(methods.initialize.mock.invocationCallOrder[0]).toBeLessThan(methods.handleRedirectPromise.mock.invocationCallOrder[0]!);
    expect(session.getSnapshot().status).toBe('ready');
  });
  it('shares concurrent silent acquisition and requests only the configured scope', async () => {
    const { methods, session } = identity();
    await session.initialize();
    await Promise.all([session.token(), session.token()]);
    expect(methods.acquireTokenSilent).toHaveBeenCalledTimes(1);
    expect(methods.acquireTokenSilent.mock.calls[0]?.[0].scopes).toEqual([config.scope]);
  });
  it('blocks absent identity without acquiring tokens', async () => {
    const { methods, session } = identity();
    await expect(session.token()).rejects.toMatchObject({ status: 'signed-out' });
    expect(methods.acquireTokenSilent).not.toHaveBeenCalled();
  });
  it('requires explicit interaction without automatic redirects', async () => {
    const { methods, session } = identity();
    await session.initialize();
    methods.acquireTokenSilent.mockRejectedValue(new InteractionRequiredAuthError('interaction_required', 'test-correlation'));
    await expect(session.token()).rejects.toMatchObject({ status: 'reauthentication' });
    await expect(session.token()).rejects.toMatchObject({ status: 'reauthentication' });
    expect(methods.loginRedirect).not.toHaveBeenCalled();
    void session.interact();
    void session.interact();
    expect(methods.loginRedirect).toHaveBeenCalledTimes(1);
  });
  it('handles failed interaction without exposing identity errors', async () => {
    const { methods, session } = identity();
    methods.loginRedirect.mockRejectedValue(new Error('private error'));
    await session.interact();
    expect(session.getSnapshot()).toEqual({ status: 'auth-error', interacting: false });
  });
});