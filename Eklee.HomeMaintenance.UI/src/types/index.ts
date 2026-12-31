export type ReminderFeatureStatus = { enabled: boolean; smtpConfigured: boolean };
export type SchedulerCadence = { interval: number; unit: 'minutes' | 'hours' };
export type ReminderSchedulerStatus = { enabled: boolean } & SchedulerCadence;
export type ReminderSchedulerRequest = { enabled: boolean } & (SchedulerCadence | { interval?: never; unit?: never });
export type SmtpSettings = { server: string; username: string; sender: string; recipient: string; port: number };
export type SmtpSettingsRequest = SmtpSettings & { secret?: string };
export type ActivityReminderRequest = { daysBefore: number; localHour: number; timeZone: string; recurring: boolean };
export type ActivityReminder = ActivityReminderRequest & {
  id: number;
  delivery: { dueDate: string; state: 'Claimed' | 'Sent' | 'Retry' | 'Failed'; attemptHour: string } | null;
};
export type JobExecution = {
  id: number;
  name: string;
  trigger: 'Manual' | 'Scheduled';
  startedAt: string;
  finishedAt: string | null;
  status: 'Running' | 'Succeeded' | 'Failed' | 'Skipped';
  outcome: string | null;
};
export interface Activity {
  id: number;
  name: string;
  description: string | null;
  isArchived: boolean;
  schedule: ActivitySchedule | null;
  nextDueDate: string | null;
  equipmentId?: number | null;
  equipmentName?: string | null;
}

export const scheduleUnits = ['days', 'weeks', 'months', 'years'] as const;

export interface ActivitySchedule {
  interval: number;
  unit: typeof scheduleUnits[number];
  firstDueDate: string;
}

export interface ActivityRequest {
  name: string;
  description: string | null;
  schedule?: ActivitySchedule | null;
  equipmentId?: number | null;
}

export interface EquipmentRequest {
  name: string;
  serialNumber: string | null;
  manufacturerName: string | null;
  warrantyDate: string | null;
  warrantyDetails: string | null;
  purchaseDate: string | null;
  notes: string | null;
}

export interface Equipment extends EquipmentRequest { id: number }

export const equipmentFields = [
  { key: 'name', label: 'Equipment name', maxLength: 200 },
  { key: 'serialNumber', label: 'Serial number', maxLength: 200 },
  { key: 'manufacturerName', label: 'Manufacturer name', maxLength: 200 },
  { key: 'purchaseDate', label: 'Purchase date', type: 'date' },
  { key: 'warrantyDate', label: 'Warranty date', type: 'date' },
  { key: 'warrantyDetails', label: 'Warranty details', maxLength: 150, multiline: true },
  { key: 'notes', label: 'Additional information', maxLength: 300, multiline: true },
] as const;

export interface MaintenanceEntry {
  id: number;
  activityId: number;
  maintenanceDate: string;
  notes: string | null;
}

export interface EntryRequest {
  activityId: number;
  maintenanceDate: string;
  notes: string | null;
}

/** Includes only the permissions to assign at creation; at least one must be true. */
/** Comma-separated exact proxy IPs; null disables forwarded HTTPS trust. */
export interface IntegrationProxySetting {
  trustedProxyIp: string | null;
}

export interface IntegrationKeyRequest {
  name: string;
  readActivities: boolean;
  readMaintenanceEntries: boolean;
}

/** Metadata retained after revocation; the prefix contains exactly three characters. */
export interface IntegrationKey extends IntegrationKeyRequest {
  id: number;
  prefix: string;
  createdAt: string;
  revoked: boolean;
}

/** The full credential is available only in the creation response. */
export interface CreatedIntegrationKey {
  metadata: IntegrationKey;
  key: string;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface PageQuery { page: number; pageSize: number }
export type RequestStatus = 'Pending' | 'Approved' | 'Declined' | 'Revoked';
export interface AccessStatus { role: 'Admin' | 'Member' | 'None'; status: RequestStatus | null; devMode?: boolean }
export interface MigrationStatus { applied: string[]; rollbackVersion: string | null; pushVersion: string | null }
export interface BackupSasStatus {
  configured: boolean;
  containerUrl: string | null;
  canDelete: boolean;
}

export interface DatabaseBackup {
  id: string;
  createdAt: string;
  size: number;
  kind: 'manual' | 'rollback';
  restoreSeries: string | null;
  isVersionCompatible: boolean;
}
export interface AccessRequest {
  id: number;
  tenantId: string;
  objectId: string;
  displayName: string | null;
  displayAddress: string | null;
  status: RequestStatus;
}
export interface ActivityQuery extends PageQuery { includeArchived: boolean }
export interface EntryQuery extends PageQuery {
  activityId?: number;
  fromDate?: string;
  toDate?: string;
}