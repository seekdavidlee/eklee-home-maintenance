export interface Activity {
  id: number;
  name: string;
  description: string | null;
  isArchived: boolean;
  schedule: ActivitySchedule | null;
  nextDueDate: string | null;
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
}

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

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface PageQuery { page: number; pageSize: number }
export interface ActivityQuery extends PageQuery { includeArchived: boolean }
export interface EntryQuery extends PageQuery {
  activityId?: number;
  fromDate?: string;
  toDate?: string;
}