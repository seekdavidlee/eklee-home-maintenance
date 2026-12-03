import { createContext, useContext } from 'react';
import type { Api } from './api';
import type { ActivityLookup } from './activityLookup';

export interface Runtime {
  api: Api;
  lookup: ActivityLookup;
  revision: number;
  changed: (activities?: boolean) => void;
}

export const RuntimeContext = createContext<Runtime | null>(null);
export function useRuntime() {
  const runtime = useContext(RuntimeContext);
  if (!runtime) throw new Error('Runtime provider is required.');
  return runtime;
}