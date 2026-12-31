import { useEffect, useEffectEvent, useState } from 'react';
import { normalizeError } from './errors';

export function useResource<T>(key: string, load: (signal: AbortSignal) => Promise<T>, retainData = false): { data?: T; error?: Error; loading: boolean; retry: () => void; replaceData: (data: T) => void } {
  const [attempt, setAttempt] = useState(0);
  const identity = `${key}:${attempt}`;
  const [state, setState] = useState<{ identity: string; data?: T; error?: Error; loading: boolean }>({ identity: '', loading: true });
  const request = useEffectEvent(load);
  useEffect(() => {
    const controller = new AbortController();
    setState(previous => ({ identity, data: retainData ? previous.data : undefined, loading: true }));
    void request(controller.signal).then(data => {
      if (!controller.signal.aborted) setState({ identity, data, loading: false });
    }).catch((error: unknown) => {
      if (!controller.signal.aborted) setState(previous => ({ identity, data: retainData ? previous.data : undefined, error: normalizeError(error), loading: false }));
    });
    return () => controller.abort();
  }, [identity, retainData]);
  return {
    ...(state.identity === identity ? state : { data: retainData ? state.data : undefined, loading: true }),
    retry: () => setAttempt(value => value + 1),
    replaceData: data => setState(previous => ({ ...previous, data })),
  };
}