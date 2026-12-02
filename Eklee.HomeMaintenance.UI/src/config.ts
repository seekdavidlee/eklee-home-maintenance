export interface AppConfig {
  clientId: string;
  authority: string;
  redirectUri: string;
  scope: string;
  apiBaseUrl: string;
}

export class ConfigurationError extends Error {}

export async function loadConfig(env: Record<string, string | undefined>, runtime: boolean): Promise<AppConfig> {
  if (!runtime) return readConfig(env);
  const response = await fetch('/config.json', { cache: 'no-store' });
  if (!response.ok) throw new ConfigurationError('Runtime configuration is unavailable.');
  const values: unknown = await response.json();
  if (!values || typeof values !== 'object' || Array.isArray(values)) {
    throw new ConfigurationError('Runtime configuration is invalid.');
  }
  const settings: Record<string, string | undefined> = {};
  for (const [key, value] of Object.entries(values)) {
    if (typeof value === 'string') settings[key] = value;
  }
  return readConfig(settings);
}

export function apiBase(value: string): string {
  const clean = value.trim().replace(/\/+$/, '');
  if (clean === '/api') return clean;
  let url: URL;
  try { url = new URL(clean); } catch { throw new ConfigurationError('API base must be /api or an HTTPS URL.'); }
  if (url.protocol !== 'https:' || url.username || url.password || url.search || url.hash) {
    throw new ConfigurationError('API base must use HTTPS without credentials, query, or fragment.');
  }
  if (url.pathname !== '/' && url.pathname !== '/api') {
    throw new ConfigurationError('API base must have no path or exactly /api.');
  }
  return `${url.origin}/api`;
}

export function readConfig(env: Record<string, string | undefined>): AppConfig {
  const required = (key: string) => {
    const value = env[key]?.trim();
    if (!value || value.includes('<') || value.includes('YOUR_')) throw new ConfigurationError(`Configure ${key}.`);
    return value;
  };
  const clientId = required('VITE_AZURE_AD_CLIENT_ID');
  const authority = required('VITE_AZURE_AD_AUTHORITY');
  const redirectUri = required('VITE_AZURE_AD_REDIRECT_URI');
  const scope = required('VITE_API_SCOPE');
  const guid = '[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}';
  if (!new RegExp(`^${guid}$`, 'i').test(clientId)) throw new ConfigurationError('SPA client ID must be a GUID.');
  if (!new RegExp(`^https://login\\.microsoftonline\\.com/${guid}/?$`, 'i').test(authority)) {
    throw new ConfigurationError('Authority must use a specific tenant GUID on login.microsoftonline.com.');
  }
  let redirect: URL;
  try { redirect = new URL(redirectUri); } catch { throw new ConfigurationError('Redirect URI must be an absolute registered URL.'); }
  if ((redirect.protocol !== 'https:' && !(redirect.protocol === 'http:' && ['localhost', '127.0.0.1', '[::1]'].includes(redirect.hostname))) || redirect.username || redirect.password || redirect.search || redirect.hash) {
    throw new ConfigurationError('Redirect URI requires HTTPS or loopback HTTP, without credentials, query, or fragment.');
  }
  if (!/^(api:\/\/|https:\/\/)[^\s]+\/[^/\s]+$/.test(scope) || scope.endsWith('/.default')) {
    throw new ConfigurationError('Configure one fully qualified delegated API scope, not .default.');
  }
  return { clientId, authority, redirectUri, scope, apiBaseUrl: apiBase(env.VITE_API_BASE_URL || '/api') };
}