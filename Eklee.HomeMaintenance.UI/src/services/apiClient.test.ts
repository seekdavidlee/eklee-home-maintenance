import axios, { AxiosError, AxiosHeaders } from 'axios';
import type { AxiosAdapter } from 'axios';
import { describe, expect, it, vi } from 'vitest';
import type { Session } from '../auth/session';
import { createApi } from './api';
import { createApiClient } from './apiClient';
import { AccessError, normalizeError } from './errors';

function setup(status = 200, data: unknown = {}) {
  const token = vi.fn().mockResolvedValue('test-access-token');
  const setStatus = vi.fn();
  const adapter = vi.fn<AxiosAdapter>(async request => {
    const response = { data, status, statusText: '', headers: new AxiosHeaders(), config: request };
    if (status >= 400) throw new AxiosError('internal error', '', request, undefined, response);
    return response;
  });
  const session = { config: { apiBaseUrl: '/api' }, token, setStatus } as unknown as Session;
  return { client: createApiClient(session, adapter), token, setStatus, adapter };
}

describe('authenticated live client', () => {
  it('joins one /api and sends an API access token', async () => {
    const { client, adapter } = setup();
    await client.get('/activities');
    const request = adapter.mock.calls[0]![0];
    expect(axios.getUri(request)).toBe('/api/activities');
    expect(request.headers.get('Authorization')).toBe('Bearer test-access-token');
  });
  it.each([['GET', '/equipment'], ['POST', '/equipment'], ['GET', '/equipment/1']])('authenticates %s %s', async (method, url) => {
    const { client, adapter } = setup();
    await client.request({ method, url });
    const request = adapter.mock.calls[0]![0];
    expect(axios.getUri(request)).toBe(`/api${url}`);
    expect(request.headers.get('Authorization')).toBe('Bearer test-access-token');
  });
  it.each(['/access/me', '/access/requests', '/access/requests/1/approve', '/access/requests/1/decline', '/access/requests/1/revoke'])('authenticates access path %s', async url => {
    const { client, adapter } = setup();
    await client.get(url);
    expect(adapter.mock.calls[0]![0].headers.get('Authorization')).toBe('Bearer test-access-token');
  });
  it.each(['/reminders/status', '/reminders/smtp', '/jobs/executions', '/jobs/trigger', '/activities/1/reminders', '/activities/1/reminders/2'])('authenticates reminder and job path %s', async url => {
    const { client, adapter } = setup();
    await client.get(url);
    const request = adapter.mock.calls[0]![0];
    expect(axios.getUri(request)).toBe(`/api${url}`);
    expect(request.headers.get('Authorization')).toBe('Bearer test-access-token');
  });
  it('authenticates scheduler status and updates through the API service', async () => {
    const settings = { enabled: true, interval: 2, unit: 'hours' } as const;
    const { client, adapter } = setup(200, settings);
    const api = createApi(client);
    await expect(api.getScheduler(new AbortController().signal)).resolves.toEqual(settings);
    await expect(api.saveScheduler(settings)).resolves.toEqual(settings);
    expect(adapter.mock.calls.map(([request]) => [request.method, axios.getUri(request), request.headers.get('Authorization')])).toEqual([
      ['get', '/api/jobs/scheduler', 'Bearer test-access-token'],
      ['put', '/api/jobs/scheduler', 'Bearer test-access-token'],
    ]);
    expect(adapter.mock.calls[1]?.[0].data).toBe(JSON.stringify(settings));
  });
  it('authenticates migration status and actions through the API service', async () => {
    const { client, adapter } = setup();
    const api = createApi(client);
    const version = '20261205235735';
    await api.getMigrations(new AbortController().signal);
    await api.changeMigration(version, 'rollback');
    await api.changeMigration(version, 'push');
    expect(adapter.mock.calls.map(([request]) => [request.method, axios.getUri(request), request.headers.get('Authorization')])).toEqual([
      ['get', '/api/database/migrations', 'Bearer test-access-token'],
      ['post', `/api/database/migrations/${version}/rollback`, 'Bearer test-access-token'],
      ['post', `/api/database/migrations/${version}/push`, 'Bearer test-access-token'],
    ]);
  });
  it('authenticates backup operations through the API service', async () => {
    const { client, adapter } = setup();
    const api = createApi(client);
    const id = '1234567890123456789-0123456789abcdef0123456789abcdef.db';
    await api.listBackups(new AbortController().signal);
    await api.createBackup();
    await api.restoreBackup(id);
    await api.deleteBackup(id);
    await api.getBackupSas(new AbortController().signal);
    await api.saveBackupSas('fixture');
    await api.removeBackupSas();
    expect(adapter.mock.calls.map(([request]) => [request.method, axios.getUri(request), request.headers.get('Authorization')])).toEqual([
      ['get', '/api/database/backups', 'Bearer test-access-token'],
      ['post', '/api/database/backups', 'Bearer test-access-token'],
      ['post', `/api/database/backups/${id}/restore`, 'Bearer test-access-token'],
      ['delete', `/api/database/backups/${id}`, 'Bearer test-access-token'],
      ['get', '/api/database/backups/sas', 'Bearer test-access-token'],
      ['put', '/api/database/backups/sas', 'Bearer test-access-token'],
      ['delete', '/api/database/backups/sas', 'Bearer test-access-token'],
    ]);
    expect(adapter.mock.calls[5]?.[0].data).toBe(JSON.stringify({ connectionString: 'fixture' }));
  });
  it('authenticates integration key operations through the API service', async () => {
    const { client, adapter } = setup();
    const api = createApi(client);
    await api.listIntegrationKeys({ page: 1, pageSize: 20 });
    await api.createIntegrationKey({ name: 'Reports', readActivities: true, readMaintenanceEntries: false });
    await api.revokeIntegrationKey(1);
    await api.getIntegrationProxy();
    await api.saveIntegrationProxy({ trustedProxyIp: '172.30.0.2' });
    expect(adapter.mock.calls.map(([request]) => [request.method, axios.getUri(request), request.headers.get('Authorization')])).toEqual([
      ['get', '/api/integration-keys?page=1&pageSize=20', 'Bearer test-access-token'],
      ['post', '/api/integration-keys', 'Bearer test-access-token'],
      ['post', '/api/integration-keys/1/revoke', 'Bearer test-access-token'],
      ['get', '/api/integration-keys/proxy', 'Bearer test-access-token'],
      ['put', '/api/integration-keys/proxy', 'Bearer test-access-token'],
    ]);
    expect(adapter.mock.calls[4]?.[0].data).toBe(JSON.stringify({ trustedProxyIp: '172.30.0.2' }));
  });
  it.each(['/integration-keys/1', '/integration-keys/1/other', '/integration-keys/../revoke'])('blocks unsupported integration key path %s', async url => {
    const { client, token, adapter } = setup();
    await expect(client.post(url)).rejects.toThrow();
    expect(token).not.toHaveBeenCalled();
    expect(adapter).not.toHaveBeenCalled();
  });
  it('surfaces the sanitized SAS validation message only for backup requests', async () => {
    const { client } = setup(422, { error: { message: 'The SAS has expired.' } });
    await expect(createApi(client).saveBackupSas('fixture')).rejects.toThrow('The SAS has expired.');
    await expect(client.get('/activities')).rejects.toThrow('Check the highlighted fields.');
  });
  it.each(['/database/backups/../restore', '/database/backups/not-a-backup/restore', '/database/backups/not-a-backup', '/database/backups/extra'])('blocks unsupported backup path %s', async url => {
    const { client, token, adapter } = setup();
    await expect(client.post(url)).rejects.toThrow();
    expect(token).not.toHaveBeenCalled();
    expect(adapter).not.toHaveBeenCalled();
  });
  it.each(['/database/migrations/../push', '/database/migrations/123/push', '/database/migrations/20261205235735/other', '/database/migrations/20261205235735/push/extra'])('blocks unsupported migration path %s', async url => {
    const { client, token, adapter } = setup();
    await expect(client.get(url)).rejects.toThrow();
    expect(token).not.toHaveBeenCalled();
    expect(adapter).not.toHaveBeenCalled();
  });
  it.each(['/reminders/other', '/reminders/smtp/extra', '/jobs/other', '/jobs/trigger/extra', '/activities/1/reminders/2/extra', '/activities/../reminders'])('blocks unsupported reminder and job path %s', async url => {
    const { client, token, adapter } = setup();
    await expect(client.get(url)).rejects.toThrow();
    expect(token).not.toHaveBeenCalled();
    expect(adapter).not.toHaveBeenCalled();
  });
  it.each(['/access/requests/1', '/access/requests/1/other', '/access/requests/../activities'])('blocks unsupported access path %s', async url => {
    const { client, token } = setup();
    await expect(client.get(url)).rejects.toThrow();
    expect(token).not.toHaveBeenCalled();
  });
  it.each(['/equipment/export', '/equipment/1/archive'])('blocks unsupported equipment path %s', async url => {
    const { client, token, adapter } = setup();
    await expect(client.get(url)).rejects.toThrow();
    expect(token).not.toHaveBeenCalled();
    expect(adapter).not.toHaveBeenCalled();
  });
  it('never falls through after failed acquisition', async () => {
    const { client, token, adapter } = setup();
    token.mockRejectedValue(new AccessError('reauthentication'));
    await expect(client.get('/activities')).rejects.toMatchObject({ status: 'reauthentication' });
    expect(adapter).not.toHaveBeenCalled();
  });
  it.each([[401, 'unauthorized'], [403, 'forbidden']])('distinguishes %i and never retries writes', async (status, expected) => {
    const { client, adapter, setStatus } = setup(Number(status));
    await expect(client.post('/activities', {})).rejects.toMatchObject({ status: expected });
    expect(setStatus).toHaveBeenCalledWith(expected);
    expect(adapter).toHaveBeenCalledTimes(1);
  });
  it('blocks bearer-token exfiltration to arbitrary destinations', async () => {
    const { client, adapter, token } = setup();
    await expect(client.get('https://other.test/api/activities')).rejects.toThrow();
    expect(token).not.toHaveBeenCalled();
    expect(adapter).not.toHaveBeenCalled();
  });
  it('pins transport to the configured origin even when a caller overrides baseURL', async () => {
    const { client, adapter } = setup();
    await client.get('/activities', { baseURL: 'https://other.test/api' });
    expect(axios.getUri(adapter.mock.calls[0]![0])).toBe('/api/activities');
  });
  it('cancels before transport', async () => {
    const { client, adapter } = setup();
    const controller = new AbortController();
    controller.abort();
    await expect(client.get('/activities', { signal: controller.signal })).rejects.toThrow();
    expect(adapter).not.toHaveBeenCalled();
  });
  it.each([400, 404, 409, 422, 500, 503])('maps %i to safe errors', async status => {
    const { client } = setup(status);
    await expect(client.get('/activities')).rejects.toMatchObject({ status });
    await expect(client.get('/activities')).rejects.not.toThrow('internal error');
  });
  it('parses dictionary field details defensively', () => {
    const response = { status: 422, data: { error: { details: { Name: ['Name is required'], Notes: { unsafe: 'no' } } } } };
    const error = normalizeError(new AxiosError('private', '', undefined, undefined, response as never));
    expect(error).toMatchObject({ fields: { name: 'Name is required' } });
  });
  it('parses validator field details and combines messages for the same field', () => {
    const response = { status: 422, data: { error: { code: 'VALIDATION_ERROR', details: [
      { field: 'Schedule.FirstDueDate', message: 'Enter a date.' },
      { field: 'Schedule.FirstDueDate', message: 'Use YYYY-MM-DD.' },
      { field: 'Notes', message: { invalid: true } },
    ] } } };
    const error = normalizeError(new AxiosError('private', '', undefined, undefined, response as never));
    expect(error).toMatchObject({ status: 422, fields: { 'schedule.firstduedate': 'Enter a date. Use YYYY-MM-DD.' } });
    expect(error).not.toHaveProperty('fields.notes');
  });
});