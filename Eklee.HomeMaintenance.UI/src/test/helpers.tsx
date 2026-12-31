import { useState } from 'react';
import type { ReactNode } from 'react';
import { ThemeProvider } from '@mui/material';
import { MemoryRouter } from 'react-router-dom';
import { vi } from 'vitest';
import type { Session } from '../auth/session';
import { SessionContext } from '../auth/context';
import { AccessVisibilityContext } from '../auth/accessContext';
import { RuntimeContext } from '../services/Runtime';
import type { Api } from '../services/api';
import { ActivityLookup } from '../services/activityLookup';
import { theme } from '../theme';

export const activity = { id: 1, name: 'Activity one', description: 'Description', isArchived: false, schedule: null, nextDueDate: null };
export const entry = { id: 12, activityId: 1, maintenanceDate: '2026-11-08', notes: 'Entry notes' };

export function testApi() {
  return {
    getAccess: vi.fn().mockResolvedValue({ role: 'Admin', status: null }),
    getMigrations: vi.fn().mockResolvedValue({ applied: [], rollbackVersion: null, pushVersion: null }),
    listBackups: vi.fn().mockResolvedValue([]),
    getBackupSas: vi.fn().mockResolvedValue({ configured: false, containerUrl: null, canDelete: true }),
    saveBackupSas: vi.fn().mockResolvedValue({ configured: true, containerUrl: 'https://account.blob.core.windows.net/backups', canDelete: false }),
    removeBackupSas: vi.fn().mockResolvedValue(undefined),
    createBackup: vi.fn().mockResolvedValue(undefined),
    restoreBackup: vi.fn().mockResolvedValue(undefined),
    deleteBackup: vi.fn().mockResolvedValue(undefined),
    listIntegrationKeys: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 20, totalCount: 0 }),
    getIntegrationProxy: vi.fn().mockResolvedValue({ trustedProxyIp: null }),
    saveIntegrationProxy: vi.fn(),
    createIntegrationKey: vi.fn(),
    revokeIntegrationKey: vi.fn().mockResolvedValue(undefined),
    changeMigration: vi.fn().mockResolvedValue(undefined),
    requestAccess: vi.fn().mockResolvedValue({ role: 'None', status: 'Pending' }),
    listAccessRequests: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 20, totalCount: 0 }),
    decideAccess: vi.fn().mockResolvedValue(undefined),
    listActivities: vi.fn().mockResolvedValue({ items: [activity], page: 1, pageSize: 100, totalCount: 1 }),
    getActivity: vi.fn().mockResolvedValue(activity),
    createActivity: vi.fn().mockResolvedValue(activity),
    updateActivity: vi.fn().mockResolvedValue(activity),
    archiveActivity: vi.fn().mockResolvedValue({ ...activity, isArchived: true }),
    listEquipment: vi.fn().mockResolvedValue([]),
    createEquipment: vi.fn(),
    listEquipmentPage: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 20, totalCount: 0 }),
    getEquipment: vi.fn(),
    updateEquipment: vi.fn(),
    listEntries: vi.fn().mockResolvedValue({ items: [entry], page: 1, pageSize: 20, totalCount: 1 }),
    getEntry: vi.fn().mockResolvedValue(entry),
    createEntry: vi.fn().mockResolvedValue(entry),
    updateEntry: vi.fn().mockResolvedValue(entry),
    deleteEntry: vi.fn().mockResolvedValue(undefined),
    getReminderStatus: vi.fn().mockResolvedValue({ enabled: false, smtpConfigured: false }),
    getSmtp: vi.fn().mockResolvedValue(null),
    saveSmtp: vi.fn(),
    listReminders: vi.fn().mockResolvedValue([]),
    saveReminder: vi.fn(),
    deleteReminder: vi.fn().mockResolvedValue(undefined),
    listJobs: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 20, totalCount: 0 }),
    getScheduler: vi.fn().mockResolvedValue({ enabled: false, interval: 5, unit: 'minutes' }),
    saveScheduler: vi.fn(),
    triggerJobs: vi.fn().mockResolvedValue([]),
  };
}

export function TestProviders({ api, path = '/', children }: { api: Api; path?: string; children: ReactNode }) {
  const [lookup] = useState(() => new ActivityLookup(api));
  const [revision, setRevision] = useState(0);
  const [session] = useState(() => {
    const snapshot = { status: 'ready', interacting: false };
    return { getSnapshot: () => snapshot, subscribe: () => () => {}, interact: vi.fn() } as unknown as Session;
  });
  return <ThemeProvider theme={theme}><SessionContext.Provider value={session}>
    <RuntimeContext.Provider value={{ api, lookup, revision, changed: (activities = false) => { if (activities) lookup.invalidate(); setRevision(value => value + 1); } }}>
      <AccessVisibilityContext.Provider value={true}>
        <MemoryRouter initialEntries={[path]}>{children}</MemoryRouter>
      </AccessVisibilityContext.Provider>
    </RuntimeContext.Provider>
  </SessionContext.Provider></ThemeProvider>;
}