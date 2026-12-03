import { useState } from 'react';
import { Box, Button, Dialog, DialogContent, DialogTitle, MenuItem, Stack, TextField, Typography } from '@mui/material';
import Add from '@mui/icons-material/Add';
import SaveOutlined from '@mui/icons-material/SaveOutlined';
import { scheduleUnits } from '../types';
import type { Activity, ActivitySchedule, Equipment, EquipmentRequest } from '../types';
import { useRuntime } from '../services/Runtime';
import { activityErrors, calendarDate, localToday } from '../services/validation';
import { useMutation } from '../services/useMutation';
import { useResource } from '../services/useResource';
import { ApiError } from '../services/errors';
import { Failure } from './States';
import { useSession } from '../auth/context';

const equipmentFields = [
  { key: 'name', label: 'Equipment name', maxLength: 200 },
  { key: 'serialNumber', label: 'Serial number', maxLength: 200 },
  { key: 'manufacturerName', label: 'Manufacturer name', maxLength: 200 },
  { key: 'purchaseDate', label: 'Purchase date', type: 'date' },
  { key: 'warrantyDate', label: 'Warranty date', type: 'date' },
  { key: 'warrantyDetails', label: 'Warranty details', maxLength: 4000, multiline: true },
  { key: 'notes', label: 'Additional information', maxLength: 300, multiline: true },
] as const;

const emptyEquipment: EquipmentRequest = {
  name: '', serialNumber: null, manufacturerName: null, purchaseDate: null,
  warrantyDate: null, warrantyDetails: null, notes: null,
};

export function ActivityForm({ activity, saved, cancel, busyChanged }: {
  activity?: Activity;
  saved: (activity: Activity) => void;
  cancel: () => void;
  busyChanged?: (busy: boolean) => void;
}) {
  const { api, changed } = useRuntime();
  const [name, setName] = useState(activity?.name || '');
  const [description, setDescription] = useState(activity?.description || '');
  const [interval, setInterval] = useState(String(activity?.schedule?.interval ?? 1));
  const [unit, setUnit] = useState<ActivitySchedule['unit']>(activity?.schedule?.unit ?? 'months');
  const [firstDueDate, setFirstDueDate] = useState(() => activity ? activity.schedule?.firstDueDate ?? '' : localToday());
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [equipmentId, setEquipmentId] = useState(activity?.equipmentId ?? null);
  const [addedEquipment, setAddedEquipment] = useState<Equipment[]>([]);
  const [equipmentDraft, setEquipmentDraft] = useState<EquipmentRequest | null>(null);
  const [equipmentErrors, setEquipmentErrors] = useState<Record<string, string>>({});
  const equipmentList = useResource('equipment', signal => api.listEquipment(signal));
  const selectedEquipment = addedEquipment.find(item => item.id === equipmentId)
    ?? equipmentList.data?.find(item => item.id === equipmentId);
  const selectedDetails = selectedEquipment ? equipmentFields
    .filter(field => field.key !== 'name' && selectedEquipment[field.key]) : [];
  const equipmentOptions = new Map((equipmentList.data ?? []).map(item => [item.id, item.name]));
  if (activity?.equipmentId && !equipmentOptions.has(activity.equipmentId)) {
    equipmentOptions.set(activity.equipmentId, activity.equipmentName || `Equipment #${activity.equipmentId}`);
  }
  for (const item of addedEquipment) equipmentOptions.set(item.id, item.name);
  const mutation = useMutation();
  const equipmentMutation = useMutation();
  const saving = mutation.pending || equipmentMutation.pending;
  const fields = { ...errors, ...(mutation.error instanceof ApiError ? mutation.error.fields : {}) };
  const equipmentSaveFields = { ...equipmentErrors, ...(equipmentMutation.error instanceof ApiError ? equipmentMutation.error.fields : {}) };
  const saveEquipment = () => {
    if (!equipmentDraft || saving) return;
    const body = { ...equipmentDraft, name: equipmentDraft.name.trim() };
    const validation: Record<string, string> = {};
    if (!body.name) validation.name = 'A nonblank equipment name is required.';
    for (const field of equipmentFields) {
      const value = body[field.key];
      if (!value) continue;
      if ('type' in field && !calendarDate(value)) validation[field.key.toLowerCase()] = 'Enter a valid calendar date.';
      if ('maxLength' in field && value.length > field.maxLength) validation[field.key.toLowerCase()] = `Use at most ${field.maxLength} characters.`;
    }
    setEquipmentErrors(validation);
    if (Object.keys(validation).length) return;
    busyChanged?.(true);
    void equipmentMutation.run(async () => {
      try { return await api.createEquipment(body); }
      finally { busyChanged?.(false); }
    }, item => {
      setAddedEquipment(current => [...current, item]);
      setEquipmentId(item.id);
      setEquipmentDraft(null);
    });
  };
  const submit = () => {
    if (saving) return;
    if (equipmentDraft) { saveEquipment(); return; }
    const body = { name: name.trim(), description: description || null,
      schedule: { interval: Number(interval), unit, firstDueDate }, equipmentId };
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
          disabled={saving || Boolean(equipmentDraft)} slotProps={{ inputLabel: { shrink: true }, select: { native: true } }}>
          <option value="">No equipment</option>
          {[...equipmentOptions].map(([id, label]) => <option key={id} value={id}>{label}</option>)}
        </TextField>
        {!equipmentDraft && <Button type="button" startIcon={<Add />} disabled={saving} sx={{ flexShrink: 0 }}
          onClick={() => { setEquipmentErrors({}); setEquipmentDraft(emptyEquipment); }}>Add equipment</Button>}
      </Stack>
      {equipmentList.error && <Failure error={equipmentList.error} retry={equipmentList.retry} />}
      {!equipmentDraft && selectedEquipment && selectedDetails.length > 0 && <Box component="details" sx={{ overflowWrap: 'anywhere' }}>
        <Box component="summary" sx={{ cursor: 'pointer' }}>Equipment details</Box>
        <Box component="dl" sx={{ my: 1 }}>
          {selectedDetails.map(field => <Box key={field.key} sx={{ mb: 1 }}>
            <Typography component="dt" variant="subtitle2">{field.label}</Typography>
            <Typography component="dd" sx={{ m: 0, whiteSpace: 'pre-wrap' }}>{selectedEquipment[field.key]}</Typography>
          </Box>)}
        </Box>
      </Box>}
      {equipmentDraft && <Stack component="fieldset" spacing={1.5} sx={{ m: 0, minWidth: 0, border: 1, borderColor: 'divider', borderRadius: 1, p: 2 }}>
        <Typography component="legend" variant="subtitle2">New equipment</Typography>
        {equipmentMutation.error && <Failure error={equipmentMutation.error} />}
        {equipmentFields.map(field => {
          const value = equipmentDraft[field.key] ?? '';
          const error = equipmentSaveFields[field.key.toLowerCase()];
          return <TextField key={field.key} label={field.label} value={value}
            required={field.key === 'name'} autoFocus={field.key === 'name'} disabled={saving}
            type={'type' in field ? field.type : 'text'} multiline={'multiline' in field} minRows={'multiline' in field ? 2 : undefined}
            onChange={event => {
              const next = event.target.value;
              setEquipmentDraft(field.key === 'name' ? { ...equipmentDraft, name: next } : { ...equipmentDraft, [field.key]: next || null });
              setEquipmentErrors({});
            }}
            error={Boolean(error)} helperText={error || (field.key === 'notes' ? `${value.length}/300` : undefined)}
            slotProps={{ inputLabel: { shrink: 'type' in field ? true : undefined }, htmlInput: { maxLength: 'maxLength' in field ? field.maxLength : undefined } }} />;
        })}
        <Stack direction="row" spacing={1} sx={{ justifyContent: 'flex-end', flexWrap: 'wrap' }}>
          <Button type="button" disabled={saving} onClick={() => setEquipmentDraft(null)}>Cancel equipment</Button>
          <Button type="button" disabled={saving} onClick={saveEquipment} startIcon={<SaveOutlined />}>
            {equipmentMutation.pending ? 'Saving equipment...' : 'Save equipment'}
          </Button>
        </Stack>
      </Stack>}
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
        <TextField label="Repeat every" type="number" required fullWidth value={interval} onChange={event => { setInterval(event.target.value); setErrors({}); }} error={Boolean(fields['schedule.interval'])} helperText={fields['schedule.interval']} disabled={mutation.pending} slotProps={{ htmlInput: { min: 1, max: 999, step: 1 } }} />
        <TextField label="Interval unit" select fullWidth value={unit} onChange={event => { const selected = scheduleUnits.find(option => option === event.target.value); if (selected) setUnit(selected); }} error={Boolean(fields['schedule.unit'])} helperText={fields['schedule.unit']} disabled={mutation.pending}>
          {scheduleUnits.map(option => <MenuItem key={option} value={option}>{option}</MenuItem>)}
        </TextField>
        <TextField label="First due date" type="date" required fullWidth value={firstDueDate} onChange={event => { setFirstDueDate(event.target.value); setErrors({}); }} error={Boolean(fields['schedule.firstduedate'])} helperText={fields['schedule.firstduedate']} disabled={mutation.pending} slotProps={{ inputLabel: { shrink: true } }} />
      </Stack>
      <Stack direction="row" spacing={1} sx={{ justifyContent: 'flex-end', flexWrap: 'wrap', gap: 1 }}>
        <Button onClick={cancel} disabled={saving}>Cancel</Button>
        <Button type="submit" variant="contained" startIcon={<SaveOutlined />} disabled={saving || Boolean(equipmentDraft)}>{mutation.pending ? 'Saving activity...' : activity ? 'Save activity' : 'Create activity'}</Button>
      </Stack>
    </Stack>
  </Box>;
}

export function ActivityDialog({ activity, close, saved }: { activity?: Activity; close: () => void; saved: (activity: Activity) => void }) {
  const [busy, setBusy] = useState(false);
  const { status } = useSession();
  return <Dialog open={status === 'ready'} keepMounted fullWidth maxWidth="sm" onClose={() => { if (!busy) close(); }} aria-labelledby="activity-dialog-title">
    <DialogTitle id="activity-dialog-title">{activity ? 'Edit activity' : 'Create activity'}</DialogTitle>
    <DialogContent sx={{ pt: '12px !important' }}>
      <ActivityForm activity={activity} saved={saved} cancel={close} busyChanged={setBusy} />
    </DialogContent>
  </Dialog>;
}