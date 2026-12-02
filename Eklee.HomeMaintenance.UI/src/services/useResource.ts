import { useEffect, useEffectEvent, useState } from 'react';
import { normalizeError } from './errors';

export function useResource<T>(key: string, load: (signal: AbortSignal) => Promise<T>): { data?: T; error?: Error; loading: boolean; retry: () => void } {
  const [attempt, setAttempt] = useState(0);
  const identity = `${key}:${attempt}`;
  const [state, setState] = useState<{ identity: string; data?: T; error?: Error; loading: boolean }>({ identity: '', loading: true });
  const request = useEffectEvent(load);
  useEffect(() => {
    const controller = new AbortController();
    setState({ identity, loading: true });
    void request(controller.signal).then(data => {
      if (!controller.signal.aborted) setState({ identity, data, loading: false });
    }).catch((error: unknown) => {
      if (!controller.signal.aborted) setState({ identity, error: normalizeError(error), loading: false });
    });
    return () => controller.abort();
  }, [identity]);
  return {
    ...(state.identity === identity ? state : { loading: true }),
    retry: () => setAttempt(value => value + 1),
  };
}