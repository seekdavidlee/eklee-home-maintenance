import type { AxiosInstance } from 'axios';
import type { AccessRequest, AccessStatus, Activity, ActivityQuery, ActivityRequest, EntryQuery, EntryRequest, Equipment, EquipmentRequest, MaintenanceEntry, PageQuery, PagedResult, RequestStatus } from '../types';

export function createApi(client: AxiosInstance) {
  const idPath = (id: number) => {
    if (!Number.isSafeInteger(id) || id <= 0) throw new Error('Identifier must be a positive integer.');
    return encodeURIComponent(String(id));
  };
  return {
    getAccess: async (signal?: AbortSignal) => (await client.get<AccessStatus>('/access/me', { signal })).data,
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
  };
}

export type Api = ReturnType<typeof createApi>;