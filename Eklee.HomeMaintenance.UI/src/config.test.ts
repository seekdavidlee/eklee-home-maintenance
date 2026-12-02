import { afterEach, describe, expect, it, vi } from 'vitest';
import { apiBase, loadConfig, readConfig } from './config';

const env = {
  VITE_AZURE_AD_CLIENT_ID: '11111111-1111-1111-1111-111111111111',
  VITE_AZURE_AD_AUTHORITY: 'https://login.microsoftonline.com/22222222-2222-2222-2222-222222222222',
  VITE_AZURE_AD_REDIRECT_URI: 'http://localhost:5173',
  VITE_API_SCOPE: 'api://33333333-3333-3333-3333-333333333333/maintenance',
};

describe('public configuration', () => {
  afterEach(() => vi.unstubAllGlobals());
  it('keeps build-time configuration when runtime mode is disabled', async () => {
    const request = vi.fn();
    vi.stubGlobal('fetch', request);
    expect(await loadConfig(env, false)).toEqual(readConfig(env));
    expect(request).not.toHaveBeenCalled();
  });
  it('loads and validates uncached public runtime settings', async () => {
    const request = vi.fn().mockResolvedValue({ ok: true, json: async () => env });
    vi.stubGlobal('fetch', request);
    expect(await loadConfig({}, true)).toEqual(readConfig(env));
    expect(request).toHaveBeenCalledWith('/config.json', { cache: 'no-store' });
  });
  it.each([null, [], 'invalid', {}, { ...env, VITE_AZURE_AD_CLIENT_ID: 123 },
    { ...env, VITE_AZURE_AD_AUTHORITY: 'https://login.microsoftonline.com/common' },
    { ...env, VITE_API_BASE_URL: 'http://example.test' }])('fails closed for invalid runtime settings %#', async values => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => values }));
    await expect(loadConfig(env, true)).rejects.toThrow();
  });
  it('does not fall back to build settings when runtime config is missing', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false }));
    await expect(loadConfig(env, true)).rejects.toThrow('Runtime configuration is unavailable');
  });
  it.each(['/api', '/api/'])('preserves same-origin %s', value => expect(apiBase(value)).toBe('/api'));
  it.each(['https://example.test', 'https://example.test/api/'])('joins /api once for %s', value => expect(apiBase(value)).toBe('https://example.test/api'));
  it.each(['http://example.test/api', '//example.test/api', 'https://user:password@example.test/api', 'https://example.test/api/api', 'https://example.test/api?x=1'])('rejects unsafe base %s', value => expect(() => apiBase(value)).toThrow());
  it('accepts configured delegated scope and loopback redirect', () => expect(readConfig(env).scope).toBe(env.VITE_API_SCOPE));
  it('rejects missing configuration', () => expect(() => readConfig({})).toThrow('Configure'));
  it('rejects tenant-wide common authority', () => expect(() => readConfig({ ...env, VITE_AZURE_AD_AUTHORITY: 'https://login.microsoftonline.com/common' })).toThrow('specific tenant'));
  it('rejects application-only .default scope', () => expect(() => readConfig({ ...env, VITE_API_SCOPE: 'api://api/.default' })).toThrow('delegated'));
});