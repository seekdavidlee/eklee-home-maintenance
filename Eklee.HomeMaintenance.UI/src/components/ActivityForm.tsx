import { useState } from 'react';
import { Box, Button, Checkbox, Dialog, DialogContent, DialogTitle, FormControlLabel, MenuItem, Stack, TextField } from '@mui/material';
import SaveOutlined from '@mui/icons-material/SaveOutlined';
import { scheduleUnits } from '../types';
import type { Activity, ActivitySchedule } from '../types';
import { useRuntime } from '../services/Runtime';
import { activityErrors } from '../services/validation';
import { useMutation } from '../services/useMutation';
import { ApiError } from '../services/errors';
import { Failure } from './States';
import { useSession } from '../auth/context';

export function ActivityForm({ activity, saved, cancel, busyChanged }: {
  activity?: Activity;
  saved: (activity: Activity) => void;
  cancel: () => void;
  busyChanged?: (busy: boolean) => void;
}) {
  const { api, changed } = useRuntime();
  const [name, setName] = useState(activity?.name || '');
  const [description, setDescription] = useState(activity?.description || '');
  const [recurring, setRecurring] = useState(Boolean(activity?.schedule));
  const [interval, setInterval] = useState(String(activity?.schedule?.interval ?? 1));
  const [unit, setUnit] = useState<ActivitySchedule['unit']>(activity?.schedule?.unit ?? 'months');
  const [firstDueDate, setFirstDueDate] = useState(activity?.schedule?.firstDueDate ?? '');
  const [errors, setErrors] = useState<Record<string, string>>({});
  const mutation = useMutation();
  const fields = { ...errors, ...(mutation.error instanceof ApiError ? mutation.error.fields : {}) };
  const submit = () => {
    const body = { name: name.trim(), description: description || null,
      schedule: recurring ? { interval: Number(interval), unit, firstDueDate } : null };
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
      <FormControlLabel label="Repeats" control={<Checkbox checked={recurring} onChange={(_event, checked) => { setRecurring(checked); setErrors({}); }} disabled={mutation.pending} />} />
      {recurring && <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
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