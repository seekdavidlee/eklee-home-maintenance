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
  { key: 'warrantyDetails', label: 'Warranty details', maxLength: 4000, multiline: true },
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