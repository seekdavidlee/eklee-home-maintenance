import axios from 'axios';
import type { Activity } from '../types';
import type { Api } from './api';

export async function loadAllActivities(api: Api, signal: AbortSignal, includeArchived = true): Promise<Activity[]> {
  const records = new Map<number, Activity>();
  for (let page = 1; page <= 10000; page++) {
    signal.throwIfAborted();
    const result = await api.listActivities({ page, pageSize: 100, includeArchived }, signal);
    if (result.page !== page || result.pageSize !== 100 || !Number.isSafeInteger(result.totalCount) || result.totalCount < 0) {
      throw new Error('Invalid activity pagination response.');
    }
    result.items.forEach(activity => records.set(activity.id, activity));
    if (page * 100 >= result.totalCount) return [...records.values()].sort((first, second) => first.id - second.id);
    if (result.items.length === 0) throw new Error('Activity lookup is incomplete. Retry the lookup.');
  }
  throw new Error('Activity lookup exceeds the safe page limit.');
}

interface Pending<T> { controller: AbortController; promise: Promise<T>; users: number }

function consume<T>(pending: Pending<T>, signal: AbortSignal): Promise<T> {
  return new Promise((resolve, reject) => {
    pending.users++;
    let completed = false;
    const release = () => {
      completed = true;
      signal.removeEventListener('abort', cancel);
      pending.users--;
      if (pending.users === 0) pending.controller.abort();
    };
    const cancel = () => {
      if (completed) return;
      release();
      reject(new axios.CanceledError());
    };
    signal.addEventListener('abort', cancel, { once: true });
    if (signal.aborted) { cancel(); return; }
    pending.promise.then(value => {
      if (!completed) { release(); resolve(value); }
    }, error => {
      if (!completed) { release(); reject(error); }
    });
  });
}

export class ActivityLookup {
  private catalog: Activity[] | null = null;
  private records = new Map<number, Activity>();
  private catalogPending: Pending<Activity[]> | null = null;
  private missing = new Map<number, Pending<Activity>>();
  private generation = 0;

  constructor(private readonly api: Api) {}

  invalidate() {
    this.generation++;
    this.catalog = null;
    this.records.clear();
    this.catalogPending?.controller.abort();
    this.catalogPending = null;
    this.missing.forEach(pending => pending.controller.abort());
    this.missing.clear();
  }

  all(signal: AbortSignal): Promise<Activity[]> {
    if (signal.aborted) return Promise.reject(new axios.CanceledError());
    if (this.catalog) return Promise.resolve(this.catalog);
    if (!this.catalogPending || this.catalogPending.controller.signal.aborted) {
      const controller = new AbortController();
      const generation = this.generation;
      const promise = loadAllActivities(this.api, controller.signal).then(activities => {
        if (!controller.signal.aborted && generation === this.generation) {
          this.catalog = activities;
          activities.forEach(activity => this.records.set(activity.id, activity));
        }
        return activities;
      });
      this.catalogPending = { controller, promise, users: 0 };
      const pending = this.catalogPending;
      void promise.finally(() => { if (this.catalogPending === pending) this.catalogPending = null; }).catch(() => {});
    }
    return consume(this.catalogPending, signal);
  }

  get(id: number, signal: AbortSignal): Promise<Activity> {
    if (signal.aborted) return Promise.reject(new axios.CanceledError());
    const cached = this.records.get(id);
    if (cached) return Promise.resolve(cached);
    let pending = this.missing.get(id);
    if (!pending || pending.controller.signal.aborted) {
      const controller = new AbortController();
      const generation = this.generation;
      const promise = this.api.getActivity(id, controller.signal).then(activity => {
        if (!controller.signal.aborted && generation === this.generation) this.records.set(id, activity);
        return activity;
      });
      pending = { controller, promise, users: 0 };
      this.missing.set(id, pending);
      const current = pending;
      void promise.finally(() => { if (this.missing.get(id) === current) this.missing.delete(id); }).catch(() => {});
    }
    return consume(pending, signal);
  }

  async references(ids: number[], signal: AbortSignal): Promise<Map<number, Activity>> {
    const result = new Map<number, Activity>();
    const unique = [...new Set(ids)];
    for (let offset = 0; offset < unique.length; offset += 4) {
      const batch = await Promise.all(unique.slice(offset, offset + 4).map(id => this.get(id, signal)));
      batch.forEach(activity => result.set(activity.id, activity));
    }
    return result;
  }
}