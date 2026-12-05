import { createContext, useContext } from 'react';
import type { AccessStatus } from '../types';
import { useSession } from './context';

export const AccessContext = createContext<AccessStatus | null>(null);
export const useAccess = () => useContext(AccessContext);
export const AccessVisibilityContext = createContext(false);

export function usePrivateDialogOpen() {
	const { status } = useSession();
	const visible = useContext(AccessVisibilityContext);
	return status === 'ready' && visible;
}