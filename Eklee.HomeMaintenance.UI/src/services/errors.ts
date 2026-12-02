import axios from 'axios';

export type AccessStatus = 'signed-out' | 'ready' | 'reauthentication' | 'unauthorized' | 'forbidden' | 'auth-error';

export class AccessError extends Error {
  constructor(public readonly status: AccessStatus) { super('Application access requires attention.'); }
}

export class ApiError extends Error {
  constructor(public readonly status: number, message: string, public readonly fields: Record<string, string> = {}) { super(message); }
}

const messages: Record<number, string> = {
  400: 'The request was rejected. Check the fields and filters.',
  404: 'This record no longer exists.',
  409: 'The activity is archived. Choose an active activity for new maintenance or reassignment.',
  422: 'Check the highlighted fields.',
  500: 'Could not complete the request. Your changes are retained.',
  503: 'Service temporarily unavailable. Your changes are retained.',
};

export function normalizeError(error: unknown): Error {
  if (error instanceof AccessError || error instanceof ApiError) return error;
  if (axios.isAxiosError(error)) {
    const status = error.response?.status || 0;
    const body: unknown = error.response?.data;
    const fields: Record<string, string> = {};
    if (status === 400 || status === 422) {
      const envelope = body && typeof body === 'object' && 'error' in body ? body.error : null;
      const details = envelope && typeof envelope === 'object' && 'details' in envelope ? envelope.details : null;
      if (details && typeof details === 'object' && !Array.isArray(details)) {
        for (const [key, value] of Object.entries(details)) {
          if (Array.isArray(value) && value.every(part => typeof part === 'string')) fields[key.toLowerCase()] = value.join(' ');
          else if (typeof value === 'string') fields[key.toLowerCase()] = value;
        }
      }
    }
    return new ApiError(status, messages[status] || 'Could not reach the API. Check the connection and try again.', fields);
  }
  return new Error('Could not complete the request. Try again.');
}

export function errorMessage(error: unknown): string { return normalizeError(error).message; }