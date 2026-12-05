import { useState } from 'react';
import { Alert, Box, Button, Dialog, DialogContent, DialogTitle, Stack, TextField } from '@mui/material';
import SaveOutlined from '@mui/icons-material/SaveOutlined';
import { useNavigate } from 'react-router-dom';
import type { Activity, MaintenanceEntry } from '../types';
import { usePrivateDialogOpen } from '../auth/accessContext';
import { useRuntime } from '../services/Runtime';
import { entryErrors, localToday } from '../services/validation';
import { useMutation } from '../services/useMutation';
import { ApiError } from '../services/errors';
import { ActivitySelect } from './ActivitySelect';
import { Failure } from './States';

export function CompletionDialog({ activity, close }: { activity: Activity; close: () => void }) {
  const open = usePrivateDialogOpen();
  return <Dialog open={open} keepMounted fullWidth maxWidth="sm" aria-labelledby="log-completion-title">
    <DialogTitle id="log-completion-title">Log completion</DialogTitle>
    <DialogContent sx={{ '&&': { pt: 2 } }}>
      <EntryForm activities={[activity]} fixedActivityId={activity.id} close={close} />
    </DialogContent>
  </Dialog>;
}

export function EntryForm({ entry, activities, back, close, fixedActivityId }: {
  entry?: MaintenanceEntry;
  activities: Activity[];
  fixedActivityId?: number;
} & ({ back: string; close?: never } | { back?: never; close: () => void })) {
  const { api, changed } = useRuntime();
  const navigate = useNavigate();
  const finish = back === undefined ? close : () => navigate(back);
  const [selectedId, setActivityId] = useState<number | null>(entry?.activityId ?? null);
  const activityId = fixedActivityId ?? selectedId;
  const [date, setDate] = useState(entry?.maintenanceDate || localToday());
  const [notes, setNotes] = useState(entry?.notes || '');
  const [errors, setErrors] = useState<Record<string, string>>({});
  const mutation = useMutation();
  const fields = { ...errors, ...(mutation.error instanceof ApiError ? mutation.error.fields : {}) };
  const options = activities.filter(activity => !activity.isArchived || activity.id === entry?.activityId);
  const archived = options.find(activity => activity.id === activityId)?.isArchived;
  const submit = () => {
    const body = { activityId: activityId || 0, maintenanceDate: date, notes: notes || null };
    const validation = entryErrors(body, options, entry?.activityId);
    setErrors(validation);
    if (Object.keys(validation).length) return;
    void mutation.run(async () => {
      const result = entry ? await api.updateEntry(entry.id, body) : await api.createEntry(body);
      changed();
      return result;
    }, finish);
  };
  return <Box component="form" noValidate aria-label={entry ? 'Edit maintenance entry' : 'Record maintenance'} onSubmit={event => { event.preventDefault(); submit(); }} sx={{ maxWidth: 760, width: '100%' }}>
    <Stack spacing={2}>
      {mutation.error && <Failure error={mutation.error} />}
      {options.length === 0 && <Alert severity="info">No active activities are available.</Alert>}
      {archived && <Alert severity="info">This entry retains an archived activity. Reassignment requires an active activity.</Alert>}
      {fixedActivityId ? <TextField label="Activity" value={activities.find(activity => activity.id === fixedActivityId)?.name ?? ''} error={Boolean(fields.activityid)} helperText={fields.activityid} slotProps={{ input: { readOnly: true } }} /> : <ActivitySelect activities={options} value={activityId} onChange={id => { setActivityId(id); setErrors({}); }} error={fields.activityid} disabled={mutation.pending} />}
      <TextField label={fixedActivityId ? 'Completion date' : 'Maintenance date'} type="date" required value={date} onChange={event => { setDate(event.target.value); setErrors({}); }} error={Boolean(fields.maintenancedate)} helperText={fields.maintenancedate} disabled={mutation.pending} slotProps={{ inputLabel: { shrink: true } }} />
      <TextField label="Notes (optional)" multiline minRows={5} value={notes} onChange={event => { setNotes(event.target.value); setErrors({}); }} error={Boolean(fields.notes)} helperText={fields.notes} disabled={mutation.pending} slotProps={{ htmlInput: { maxLength: 4000 } }} />
      <Stack direction="row" spacing={1} sx={{ justifyContent: 'flex-end', flexWrap: 'wrap', gap: 1 }}>
        <Button disabled={mutation.pending} onClick={finish}>Cancel</Button>
        <Button type="submit" variant="contained" startIcon={<SaveOutlined />} disabled={mutation.pending || options.length === 0}>{mutation.pending ? 'Saving entry...' : 'Save entry'}</Button>
      </Stack>
    </Stack>
  </Box>;
}