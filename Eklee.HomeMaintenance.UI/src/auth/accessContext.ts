import { createContext, useContext } from 'react';
import type { AccessStatus } from '../types';

export const AccessContext = createContext<AccessStatus | null>(null);
export const useAccess = () => useContext(AccessContext);