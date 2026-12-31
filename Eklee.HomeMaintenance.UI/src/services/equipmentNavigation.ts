import type { Activity, ActivityQuery, ActivitySchedule, Equipment } from '../types';

export interface ActivityDraft {
  name: string;
  description: string;
  logOnly: boolean;
  interval: string;
  unit: ActivitySchedule['unit'];
  firstDueDate: string;
  equipmentId: number | null;
}

export interface EquipmentReturn {
  path: string;
  activity?: Activity;
  query?: ActivityQuery;
  draft: ActivityDraft;
  equipment?: Equipment;
}

export function equipmentReturn(state: unknown): EquipmentReturn | undefined {
  if (!state || typeof state !== 'object' || !('equipmentReturn' in state)) return;
  const value = state.equipmentReturn as EquipmentReturn | undefined;
  if (!value?.draft || !/^(\/activities|\/activities\/[1-9]\d*)$/.test(value.path)) return;
  return value;
}