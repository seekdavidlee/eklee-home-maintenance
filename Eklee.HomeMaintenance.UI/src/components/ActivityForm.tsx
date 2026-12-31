import { useState } from 'react';
import { Box, Button, Checkbox, Dialog, DialogContent, DialogTitle, FormControlLabel, MenuItem, Stack, TextField, Typography } from '@mui/material';
import Add from '@mui/icons-material/Add';
import SaveOutlined from '@mui/icons-material/SaveOutlined';
import { useLocation, useNavigate } from 'react-router-dom';
import { equipmentFields, scheduleUnits } from '../types';
import type { Activity, ActivityQuery, ActivitySchedule } from '../types';
import { useRuntime } from '../services/Runtime';
import { activityErrors, localToday } from '../services/validation';
import { equipmentReturn } from '../services/equipmentNavigation';
import { useMutation } from '../services/useMutation';
import { useResource } from '../services/useResource';
import { ApiError } from '../services/errors';
import { Failure } from './States';
import { usePrivateDialogOpen } from '../auth/accessContext';

export function ActivityForm({ activity, saved, cancel, busyChanged, query }: {
  activity?: Activity;
  query?: ActivityQuery;
  saved: (activity: Activity) => void;
  cancel: () => void;
  busyChanged?: (busy: boolean) => void;
}) {
  const { api, changed } = useRuntime();
  const location = useLocation();
  const navigate = useNavigate();
  const [restored] = useState(() => {
    const result = equipmentReturn(location.state);
    return result?.path === location.pathname && result.activity?.id === activity?.id ? result : undefined;
  });
  const draft = restored?.draft;
  const [name, setName] = useState(draft?.name ?? activity?.name ?? '');
  const [description, setDescription] = useState(draft?.description ?? activity?.description ?? '');
  const [logOnly, setLogOnly] = useState(draft?.logOnly ?? Boolean(activity && !activity.schedule));
  const [interval, setInterval] = useState(draft?.interval ?? String(activity?.schedule?.interval ?? 1));
  const [unit, setUnit] = useState<ActivitySchedule['unit']>(draft?.unit ?? activity?.schedule?.unit ?? 'months');
  const [firstDueDate, setFirstDueDate] = useState(() => draft?.firstDueDate ?? (activity ? activity.schedule?.firstDueDate ?? '' : localToday()));
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [equipmentId, setEquipmentId] = useState(restored?.equipment?.id ?? (draft ? draft.equipmentId : activity?.equipmentId ?? null));
  const equipmentList = useResource('equipment', signal => api.listEquipment(signal));
  const selectedEquipment = equipmentList.data?.find(item => item.id === equipmentId)
    ?? (restored?.equipment?.id === equipmentId ? restored.equipment : undefined);
  const selectedDetails = selectedEquipment ? equipmentFields
    .filter(field => field.key !== 'name' && selectedEquipment[field.key]) : [];
  const equipmentOptions = new Map((equipmentList.data ?? []).map(item => [item.id, item.name]));
  if (activity?.equipmentId && !equipmentOptions.has(activity.equipmentId)) {
    equipmentOptions.set(activity.equipmentId, activity.equipmentName || `Equipment #${activity.equipmentId}`);
  }
  if (restored?.equipment && !equipmentOptions.has(restored.equipment.id)) {
    equipmentOptions.set(restored.equipment.id, restored.equipment.name);
  }
  const mutation = useMutation();
  const fields = { ...errors, ...(mutation.error instanceof ApiError ? mutation.error.fields : {}) };
  const addEquipment = () => navigate('/equipment/new', { state: { equipmentReturn: {
    path: location.pathname, activity, query, draft: { name, description, logOnly, interval, unit, firstDueDate, equipmentId },
    equipment: restored?.equipment?.id === equipmentId ? restored.equipment : selectedEquipment,
  } } });
  const submit = () => {
    if (mutation.pending) return;
    const body = { name: name.trim(), description: description || null,
      schedule: logOnly ? null : { interval: Number(interval), unit, firstDueDate }, equipmentId };
    const validation = activityErrors(body);
    setErrors(validation);
    if (Object.keys(validation).length) return;
    busyChanged?.(true);
    void mutation.run(async () => {
      try {
        const result = activity ? await api.updateActivity(activity.id, body) : await api.createActivity(body);
        changed(true);
        return result;
      } finally { busyChanged?.(false); }
    }, saved);
  };
  return <Box component="form" aria-label={activity ? 'Edit activity' : 'Create activity'} noValidate onSubmit={event => { event.preventDefault(); submit(); }} sx={{ maxWidth: 760, width: '100%' }}>
    <Stack spacing={2}>
      {mutation.error && <Failure error={mutation.error} />}
      <TextField label="Name" required autoFocus value={name} onChange={event => { setName(event.target.value); setErrors({}); }} error={Boolean(fields.name)} helperText={fields.name} disabled={mutation.pending} />
      <TextField label="Description (optional)" multiline minRows={3} value={description} onChange={event => { setDescription(event.target.value); setErrors({}); }} error={Boolean(fields.description)} helperText={fields.description} disabled={mutation.pending} slotProps={{ htmlInput: { maxLength: 2000 } }} />
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' } }}>
        <TextField label="Equipment (optional)" select fullWidth value={equipmentId === null ? '' : String(equipmentId)}
          onChange={event => setEquipmentId(event.target.value ? Number(event.target.value) : null)}
          error={Boolean(fields.equipmentid)} helperText={fields.equipmentid || (equipmentList.loading ? 'Loading equipment...' : undefined)}
          disabled={mutation.pending} slotProps={{ inputLabel: { shrink: true }, select: { native: true } }}>
          <option value="">No equipment</option>
          {[...equipmentOptions].map(([id, label]) => <option key={id} value={id}>{label}</option>)}
        </TextField>
        <Button type="button" startIcon={<Add />} disabled={mutation.pending} sx={{ flexShrink: 0 }} onClick={addEquipment}>Add equipment</Button>
      </Stack>
      {equipmentList.error && <Failure error={equipmentList.error} retry={equipmentList.retry} />}
      {selectedEquipment && selectedDetails.length > 0 && <Box component="details" sx={{ overflowWrap: 'anywhere' }}>
        <Box component="summary" sx={{ cursor: 'pointer' }}>Equipment details</Box>
        <Box component="dl" sx={{ my: 1 }}>
          {selectedDetails.map(field => <Box key={field.key} sx={{ mb: 1 }}>
            <Typography component="dt" variant="subtitle2">{field.label}</Typography>
            <Typography component="dd" sx={{ m: 0, whiteSpace: 'pre-wrap' }}>{selectedEquipment[field.key]}</Typography>
          </Box>)}
        </Box>
      </Box>}
      <FormControlLabel label="Log only" control={<Checkbox checked={logOnly} disabled={mutation.pending}
        onChange={event => { setLogOnly(event.target.checked); setErrors({}); }} />} />
      {!logOnly && <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
        <TextField label="Repeat every" type="number" required fullWidth value={interval} onChange={event => { setInterval(event.target.value); setErrors({}); }} error={Boolean(fields['schedule.interval'])} helperText={fields['schedule.interval']} disabled={mutation.pending} slotProps={{ htmlInput: { min: 1, max: 999, step: 1 } }} />
        <TextField label="Interval unit" select fullWidth value={unit} onChange={event => { const selected = scheduleUnits.find(option => option === event.target.value); if (selected) setUnit(selected); }} error={Boolean(fields['schedule.unit'])} helperText={fields['schedule.unit']} disabled={mutation.pending}>
          {scheduleUnits.map(option => <MenuItem key={option} value={option}>{option}</MenuItem>)}
        </TextField>
        <TextField label="First due date" type="date" required fullWidth value={firstDueDate} onChange={event => { setFirstDueDate(event.target.value); setErrors({}); }} error={Boolean(fields['schedule.firstduedate'])} helperText={fields['schedule.firstduedate']} disabled={mutation.pending} slotProps={{ inputLabel: { shrink: true } }} />
      </Stack>}
      <Stack direction="row" spacing={1} sx={{ justifyContent: 'flex-end', flexWrap: 'wrap', gap: 1 }}>
        <Button onClick={cancel} disabled={mutation.pending}>Cancel</Button>
        <Button type="submit" variant="contained" startIcon={<SaveOutlined />} disabled={mutation.pending}>{mutation.pending ? 'Saving activity...' : activity ? 'Save activity' : 'Create activity'}</Button>
      </Stack>
    </Stack>
  </Box>;
}

export function ActivityDialog({ activity, close, saved, query }: { activity?: Activity; close: () => void; saved: (activity: Activity) => void; query?: ActivityQuery }) {
  const [busy, setBusy] = useState(false);
  const open = usePrivateDialogOpen();
  return <Dialog open={open} keepMounted fullWidth maxWidth="sm" onClose={() => { if (!busy) close(); }} aria-labelledby="activity-dialog-title">
    <DialogTitle id="activity-dialog-title">{activity ? 'Edit activity' : 'Create activity'}</DialogTitle>
    <DialogContent sx={{ pt: '12px !important' }}>
      <ActivityForm activity={activity} saved={saved} cancel={close} busyChanged={setBusy} query={query} />
    </DialogContent>
  </Dialog>;
}