export type RecurrenceUnit = 'Days' | 'Weeks' | 'Months' | 'Years';
export type MaintenanceStatus = 'Never' | 'UpToDate' | 'DueSoon' | 'Overdue';

export interface MaintenanceInterval {
  every: number;
  unit: RecurrenceUnit;
}

export interface MaintenanceTask {
  id: string;
  name: string;
  description?: string | null;
  category?: string | null;
  interval: MaintenanceInterval;
  lastCompletedUtc?: string | null;
  nextDueUtc?: string | null;
  status: MaintenanceStatus;
  isActive: boolean;
  customFields: Record<string, string>;
  createdUtc: string;
  updatedUtc: string;
  eTag?: string | null;
}

export interface MaintenanceLogEntry {
  id: string;
  taskId: string;
  completedUtc: string;
  notes?: string | null;
  customFields: Record<string, string>;
  createdUtc: string;
}

export interface TaskInput {
  name: string;
  description: string;
  category: string;
  interval: MaintenanceInterval;
  isActive: boolean;
  customFields: Record<string, string>;
}

export interface LogInput {
  completedUtc?: string;
  notes: string;
  customFields: Record<string, string>;
}
