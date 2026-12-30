import type { AxiosInstance } from 'axios';
import type { ActivityReminder, ActivityReminderRequest, JobExecution, ReminderFeatureStatus, ReminderSchedulerRequest, ReminderSchedulerStatus, SmtpSettings, SmtpSettingsRequest } from '../types';
import type { CreatedIntegrationKey, IntegrationKey, IntegrationKeyRequest, IntegrationProxySetting } from '../types';
import type { AccessRequest, AccessStatus, Activity, ActivityQuery, ActivityRequest, BackupSasStatus, DatabaseBackup, EntryQuery, EntryRequest, Equipment, EquipmentRequest, MaintenanceEntry, MigrationStatus, PageQuery, PagedResult, RequestStatus } from '../types';

export function createApi(client: AxiosInstance) {
  const idPath = (id: number) => {
    if (!Number.isSafeInteger(id) || id <= 0) throw new Error('Identifier must be a positive integer.');
    return encodeURIComponent(String(id));
  };
  return {
    getAccess: async (signal?: AbortSignal) => (await client.get<AccessStatus>('/access/me', { signal })).data,
    getMigrations: async (signal: AbortSignal) => (await client.get<MigrationStatus>('/database/migrations', { signal })).data,
    listBackups: async (signal: AbortSignal) => (await client.get<DatabaseBackup[]>('/database/backups', { signal })).data,
    getBackupSas: async (signal: AbortSignal) => (await client.get<BackupSasStatus>('/database/backups/sas', { signal })).data,
    saveBackupSas: async (connectionString: string) => (await client.put<BackupSasStatus>('/database/backups/sas', { connectionString }, { timeout: 60000 })).data,
    removeBackupSas: async () => { await client.delete('/database/backups/sas'); },
    createBackup: async () => { await client.post('/database/backups', undefined, { timeout: 230000 }); },
    restoreBackup: async (id: string) => { await client.post(`/database/backups/${encodeURIComponent(id)}/restore`, undefined, { timeout: 230000 }); },
    deleteBackup: async (id: string) => { await client.delete(`/database/backups/${encodeURIComponent(id)}`); },
    listIntegrationKeys: async (params: PageQuery, signal?: AbortSignal) =>
      (await client.get<PagedResult<IntegrationKey>>('/integration-keys', { params, signal })).data,
    getIntegrationProxy: async (signal?: AbortSignal) =>
      (await client.get<IntegrationProxySetting>('/integration-keys/proxy', { signal })).data,
    saveIntegrationProxy: async (body: IntegrationProxySetting) =>
      (await client.put<IntegrationProxySetting>('/integration-keys/proxy', body)).data,
    createIntegrationKey: async (body: IntegrationKeyRequest) =>
      (await client.post<CreatedIntegrationKey>('/integration-keys', body)).data,
    revokeIntegrationKey: async (id: number) => { await client.post(`/integration-keys/${idPath(id)}/revoke`); },
    changeMigration: async (version: string, operation: 'push' | 'rollback') => {
      await client.post<MigrationStatus>(`/database/migrations/${encodeURIComponent(version)}/${operation}`);
    },
    requestAccess: async () => (await client.post<AccessStatus>('/access/requests')).data,
    listAccessRequests: async (status: RequestStatus, params: PageQuery, signal?: AbortSignal) => (await client.get<PagedResult<AccessRequest>>('/access/requests', { params: { ...params, status }, signal })).data,
    decideAccess: async (id: number, operation: 'approve' | 'decline' | 'revoke') => { await client.post(`/access/requests/${idPath(id)}/${operation}`); },
    listActivities: async (params: ActivityQuery, signal?: AbortSignal) => (await client.get<PagedResult<Activity>>('/activities', { params, signal })).data,
    getActivity: async (id: number, signal?: AbortSignal) => (await client.get<Activity>(`/activities/${idPath(id)}`, { signal })).data,
    createActivity: async (body: ActivityRequest) => (await client.post<Activity>('/activities', body)).data,
    updateActivity: async (id: number, body: ActivityRequest) => (await client.put<Activity>(`/activities/${idPath(id)}`, body)).data,
    archiveActivity: async (id: number) => (await client.post<Activity>(`/activities/${idPath(id)}/archive`)).data,
    listEquipment: async (signal: AbortSignal) => {
      const equipment: Equipment[] = [];
      const pageSize = 100;
      for (let page = 1; ; page++) {
        const { data } = await client.get<PagedResult<Equipment>>('/equipment', { params: { page, pageSize }, signal });
        equipment.push(...data.items);
        if (data.items.length < pageSize || page * pageSize >= data.totalCount) return equipment;
      }
    },
    createEquipment: async (body: EquipmentRequest) => (await client.post<Equipment>('/equipment', body)).data,
    listEquipmentPage: async (params: PageQuery, signal?: AbortSignal) => (await client.get<PagedResult<Equipment>>('/equipment', { params, signal })).data,
    getEquipment: async (id: number, signal?: AbortSignal) => (await client.get<Equipment>(`/equipment/${idPath(id)}`, { signal })).data,
    updateEquipment: async (id: number, body: EquipmentRequest) => (await client.put<Equipment>(`/equipment/${idPath(id)}`, body)).data,
    listEntries: async (params: EntryQuery, signal?: AbortSignal) => (await client.get<PagedResult<MaintenanceEntry>>('/maintenance-entries', { params, signal })).data,
    getEntry: async (id: number, signal?: AbortSignal) => (await client.get<MaintenanceEntry>(`/maintenance-entries/${idPath(id)}`, { signal })).data,
    createEntry: async (body: EntryRequest) => (await client.post<MaintenanceEntry>('/maintenance-entries', body)).data,
    updateEntry: async (id: number, body: EntryRequest) => (await client.put<MaintenanceEntry>(`/maintenance-entries/${idPath(id)}`, body)).data,
    deleteEntry: async (id: number) => { await client.delete(`/maintenance-entries/${idPath(id)}`); },
    getReminderStatus: async (signal: AbortSignal) => (await client.get<ReminderFeatureStatus>('/reminders/status', { signal })).data,
    getSmtp: async (signal: AbortSignal) => {
      const response = await client.get<SmtpSettings>('/reminders/smtp', { signal });
      return response.status === 204 ? null : response.data;
    },
    saveSmtp: async (body: SmtpSettingsRequest) => (await client.put<SmtpSettings>('/reminders/smtp', body)).data,
    listReminders: async (activityId: number, signal: AbortSignal) =>
      (await client.get<ActivityReminder[]>(`/activities/${idPath(activityId)}/reminders`, { signal })).data,
    saveReminder: async (activityId: number, id: number | null, body: ActivityReminderRequest) => {
      const path = `/activities/${idPath(activityId)}/reminders`;
      return id === null ? (await client.post<ActivityReminder>(path, body)).data : (await client.put<ActivityReminder>(`${path}/${idPath(id)}`, body)).data;
    },
    deleteReminder: async (activityId: number, id: number) => { await client.delete(`/activities/${idPath(activityId)}/reminders/${idPath(id)}`); },
    listJobs: async (params: PageQuery, signal: AbortSignal) => (await client.get<PagedResult<JobExecution>>('/jobs/executions', { params, signal })).data,
    getScheduler: async (signal: AbortSignal) => (await client.get<ReminderSchedulerStatus>('/jobs/scheduler', { signal })).data,
    saveScheduler: async (body: ReminderSchedulerRequest) => (await client.put<ReminderSchedulerStatus>('/jobs/scheduler', body)).data,
    triggerJobs: async () => (await client.post<JobExecution[]>('/jobs/trigger', undefined, { timeout: 230000 })).data,
  };
}

export type Api = ReturnType<typeof createApi>;