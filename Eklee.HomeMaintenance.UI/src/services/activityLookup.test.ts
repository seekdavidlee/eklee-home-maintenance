import { describe, expect, it, vi } from 'vitest';
import type { Api } from './api';
import { ActivityLookup, loadAllActivities } from './activityLookup';

const record = (id: number, isArchived = false) => ({ id, name: `Activity ${id}`, description: null, isArchived });

describe('shared activity lookup', () => {
  it('loads beyond page one including archived activities', async () => {
    const listActivities = vi.fn().mockImplementation(async ({ page }: { page: number }) => ({ items: page === 1 ? Array.from({ length: 100 }, (_, index) => record(index + 1)) : [record(101, true)], page, pageSize: 100, totalCount: 101 }));
    const api = { listActivities } as unknown as Api;
    const result = await loadAllActivities(api, new AbortController().signal);
    expect(result).toHaveLength(101);
    expect(result[100]?.isArchived).toBe(true);
    expect(listActivities.mock.calls[1]?.[0]).toEqual({ page: 2, pageSize: 100, includeArchived: true });
  });
  it('shares missing archived references across rows and consumers', async () => {
    const getActivity = vi.fn().mockResolvedValue(record(200, true));
    const lookup = new ActivityLookup({ getActivity } as unknown as Api);
    const signal = new AbortController().signal;
    const [first, second] = await Promise.all([lookup.references([200, 200], signal), lookup.references([200], signal)]);
    expect(getActivity).toHaveBeenCalledTimes(1);
    expect(first.get(200)).toEqual(second.get(200));
    await lookup.get(200, signal);
    expect(getActivity).toHaveBeenCalledTimes(1);
  });
  it('cancels catalog loading when its last consumer leaves', async () => {
    let actualSignal: AbortSignal | undefined;
    const listActivities = vi.fn().mockImplementation((_query, signal) => {
      actualSignal = signal;
      return new Promise(() => {});
    });
    const lookup = new ActivityLookup({ listActivities } as unknown as Api);
    const controller = new AbortController();
    const result = lookup.all(controller.signal);
    controller.abort();
    await expect(result).rejects.toThrow();
    expect(actualSignal?.aborted).toBe(true);
  });
  it('does not cancel a shared lookup while another consumer remains', async () => {
    let finish: (value: unknown) => void = () => {};
    let actualSignal: AbortSignal | undefined;
    const api = { listActivities: vi.fn().mockImplementation((_query, signal) => {
      actualSignal = signal;
      return new Promise(resolve => { finish = resolve; });
    }) } as unknown as Api;
    const lookup = new ActivityLookup(api);
    const first = new AbortController();
    const pending = lookup.all(first.signal);
    const shared = lookup.all(new AbortController().signal);
    first.abort();
    await expect(pending).rejects.toThrow();
    expect(actualSignal?.aborted).toBe(false);
    finish({ items: [], page: 1, pageSize: 100, totalCount: 0 });
    await expect(shared).resolves.toEqual([]);
  });
  it('fails visibly instead of returning an incomplete page-one catalog', async () => {
    const api = { listActivities: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 100, totalCount: 101 }) } as unknown as Api;
    await expect(loadAllActivities(api, new AbortController().signal)).rejects.toThrow('incomplete');
  });
});