import axios from 'axios';
import type { AxiosAdapter } from 'axios';
import { apiBase } from '../config';
import type { Session } from '../auth/session';
import { AccessError, normalizeError } from './errors';

const backupPath = /^\/database\/backups(?:\/sas|\/[0-9]{19}-[a-f0-9]{32}\.db(?:\/restore)?)?$/;

export function createApiClient(session: Session, adapter?: AxiosAdapter) {
  const baseURL = apiBase(session.config.apiBaseUrl);
  const client = axios.create({ baseURL, timeout: 30000, adapter });
  client.interceptors.request.use(async request => {
    if (request.signal?.aborted) throw new axios.CanceledError();
    if (!request.url || (!backupPath.test(request.url) && !/^\/(?:(?:activities|maintenance-entries)(?:\/\d+(?:\/archive)?)?|activities\/\d+\/reminders(?:\/\d+)?|equipment(?:\/\d+)?|access\/(?:me|requests(?:\/\d+\/(?:approve|decline|revoke))?)|integration-keys(?:\/proxy|\/\d+\/revoke)?|reminders\/(?:status|smtp)|jobs\/(?:executions|scheduler|trigger)|database\/migrations(?:\/\d{14}\/(?:push|rollback))?)$/.test(request.url))) {
      throw new Error('Unsupported API path.');
    }
    request.baseURL = baseURL;
    if (import.meta.env.VITE_RUNNER_E2E !== 'true') {
      const token = await session.token();
      if (request.signal?.aborted) throw new axios.CanceledError();
      request.headers.set('Authorization', `Bearer ${token}`);
    }
    return request;
  });
  client.interceptors.response.use(response => response, (error: unknown) => {
    if (axios.isCancel(error)) return Promise.reject(error);
    if (axios.isAxiosError(error) && error.response?.status === 401) {
      session.setStatus('unauthorized');
      return Promise.reject(new AccessError('unauthorized'));
    }
    if (axios.isAxiosError(error) && error.response?.status === 403) {
      session.setStatus('forbidden');
      return Promise.reject(new AccessError('forbidden'));
    }
    return Promise.reject(normalizeError(error, axios.isAxiosError(error) && backupPath.test(error.config?.url ?? '')));
  });
  return client;
}