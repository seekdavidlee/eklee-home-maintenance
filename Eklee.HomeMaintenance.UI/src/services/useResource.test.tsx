import { act, renderHook, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { useResource } from './useResource';

describe('resource lifecycle', () => {
  it('discards stale responses and aborts replaced requests', async () => {
    const pending: { signal: AbortSignal; resolve: (value: string) => void }[] = [];
    const load = vi.fn((signal: AbortSignal) => new Promise<string>(resolve => pending.push({ signal, resolve })));
    const { result, rerender } = renderHook(({ key }) => useResource(key, load), { initialProps: { key: 'first' } });
    rerender({ key: 'second' });
    expect(pending[0]?.signal.aborted).toBe(true);
    await act(async () => { pending[1]?.resolve('new'); });
    await waitFor(() => expect(result.current.data).toBe('new'));
    await act(async () => { pending[0]?.resolve('old'); });
    expect(result.current.data).toBe('new');
  });
  it('supports explicit retry after a recoverable failure', async () => {
    const load = vi.fn().mockRejectedValueOnce(new Error('failure')).mockResolvedValueOnce('ok');
    const { result } = renderHook(() => useResource('record', load));
    await waitFor(() => expect(result.current.error).toBeDefined());
    act(() => result.current.retry());
    await waitFor(() => expect(result.current.data).toBe('ok'));
  });
  it('retains existing data through a failed refresh when requested', async () => {
    const load = vi.fn().mockResolvedValueOnce('original').mockRejectedValueOnce(new Error('failure'));
    const { result } = renderHook(() => useResource('record', load, true));
    await waitFor(() => expect(result.current.data).toBe('original'));
    act(() => result.current.retry());
    await waitFor(() => expect(result.current.error).toBeDefined());
    expect(result.current.data).toBe('original');
  });
});