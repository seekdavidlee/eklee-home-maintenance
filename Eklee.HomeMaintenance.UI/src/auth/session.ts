import { BrowserCacheLocation, InteractionRequiredAuthError, PublicClientApplication } from '@azure/msal-browser';
import type { IPublicClientApplication } from '@azure/msal-browser';
import type { AppConfig } from '../config';
import { AccessError } from '../services/errors';
import type { AccessStatus } from '../services/errors';

export interface AccessSnapshot { status: AccessStatus; interacting: boolean }

export class Session {
  private snapshot: AccessSnapshot = { status: 'signed-out', interacting: false };
  private listeners = new Set<() => void>();
  private pendingToken: Promise<string> | null = null;

  constructor(readonly instance: IPublicClientApplication, readonly config: AppConfig) {}

  subscribe = (listener: () => void) => { this.listeners.add(listener); return () => { this.listeners.delete(listener); }; };
  getSnapshot = () => this.snapshot;

  setStatus(status: AccessStatus) {
    this.snapshot = { ...this.snapshot, status };
    this.listeners.forEach(listener => listener());
  }

  async initialize() {
    await this.instance.initialize();
    const redirect = await this.instance.handleRedirectPromise();
    const account = redirect?.account || this.instance.getActiveAccount() || this.instance.getAllAccounts()[0];
    if (account) { this.instance.setActiveAccount(account); this.setStatus('ready'); }
  }

  token(): Promise<string> {
    if (this.snapshot.status !== 'ready' || this.snapshot.interacting) return Promise.reject(new AccessError(this.snapshot.status));
    if (this.pendingToken) return this.pendingToken;
    const account = this.instance.getActiveAccount();
    if (!account) { this.setStatus('signed-out'); return Promise.reject(new AccessError('signed-out')); }
    this.pendingToken = this.instance.acquireTokenSilent({ account, scopes: [this.config.scope] })
      .then(result => {
        if (this.snapshot.status !== 'ready') throw new AccessError(this.snapshot.status);
        if (!result.accessToken) { this.setStatus('unauthorized'); throw new AccessError('unauthorized'); }
        return result.accessToken;
      })
      .catch((error: unknown) => {
        if (error instanceof AccessError) throw error;
        this.setStatus(error instanceof InteractionRequiredAuthError ? 'reauthentication' : 'auth-error');
        throw new AccessError(this.snapshot.status);
      })
      .finally(() => { this.pendingToken = null; });
    return this.pendingToken;
  }

  async interact(signOut = false) {
    if (this.snapshot.interacting) return;
    this.snapshot = { ...this.snapshot, interacting: true };
    this.listeners.forEach(listener => listener());
    try {
      if (signOut) {
        this.setStatus('signed-out');
        await this.instance.logoutRedirect({ account: this.instance.getActiveAccount(), postLogoutRedirectUri: this.config.redirectUri });
      } else {
        await this.instance.loginRedirect({ scopes: [this.config.scope], redirectUri: this.config.redirectUri, prompt: 'select_account' });
      }
    } catch {
      this.snapshot = { status: 'auth-error', interacting: false };
      this.listeners.forEach(listener => listener());
    }
  }
}

export function createSession(config: AppConfig): Session {
  return new Session(new PublicClientApplication({
    auth: { clientId: config.clientId, authority: config.authority, redirectUri: config.redirectUri },
    cache: { cacheLocation: BrowserCacheLocation.SessionStorage },
  }), config);
}