import type { LogInput, MaintenanceLogEntry, MaintenanceTask, TaskInput } from './types';

const apiBaseUrl = import.meta.env.VITE_API_BASE_URL ?? '';

async function request<T>(path: string, options: RequestInit = {}, accessToken?: string): Promise<T> {
  const headers = new Headers(options.headers);
  headers.set('Content-Type', 'application/json');
  if (accessToken) {
    headers.set('Authorization', `Bearer ${accessToken}`);
  }

  const response = await fetch(`${apiBaseUrl}${path}`, { ...options, headers });
  if (!response.ok) {
    const message = await response.text();
    throw new Error(message || `Request failed with status ${response.status}`);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  return response.json() as Promise<T>;
}

export function getTasks(accessToken?: string) {
  return request<MaintenanceTask[]>('/api/tasks', {}, accessToken);
}

export function createTask(input: TaskInput, accessToken?: string) {
  return request<MaintenanceTask>('/api/tasks', {
    method: 'POST',
    body: JSON.stringify(input),
  }, accessToken);
}

export function updateTask(id: string, input: TaskInput, eTag: string, accessToken?: string) {
  return request<MaintenanceTask>(`/api/tasks/${id}`, {
    method: 'PUT',
    headers: { 'If-Match': eTag },
    body: JSON.stringify(input),
  }, accessToken);
}

export function deleteTask(id: string, accessToken?: string) {
  return request<void>(`/api/tasks/${id}`, { method: 'DELETE' }, accessToken);
}

export function getLogs(taskId: string, accessToken?: string) {
  return request<MaintenanceLogEntry[]>(`/api/tasks/${taskId}/logs`, {}, accessToken);
}

export function createLog(taskId: string, input: LogInput, accessToken?: string) {
  return request<MaintenanceLogEntry>(`/api/tasks/${taskId}/logs`, {
    method: 'POST',
    body: JSON.stringify({
      ...input,
      completedUtc: input.completedUtc ? new Date(input.completedUtc).toISOString() : undefined,
    }),
  }, accessToken);
}
