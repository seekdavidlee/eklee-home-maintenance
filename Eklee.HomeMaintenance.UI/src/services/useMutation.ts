import { useEffect, useRef, useState } from 'react';
import { normalizeError } from './errors';

export function useMutation() {
  const busy = useRef(false);
  const mounted = useRef(true);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<Error | null>(null);
  useEffect(() => { mounted.current = true; return () => { mounted.current = false; }; }, []);
  async function run<T>(write: () => Promise<T>, success: (result: T) => void) {
    if (busy.current) return;
    busy.current = true;
    setPending(true);
    setError(null);
    try {
      const result = await write();
      if (mounted.current) success(result);
    } catch (failure) {
      if (mounted.current) setError(normalizeError(failure));
    } finally {
      busy.current = false;
      if (mounted.current) setPending(false);
    }
  }
  return { pending, error, run };
}