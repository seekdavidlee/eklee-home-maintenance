import { useState } from 'react';
import { Box, Button, Dialog, DialogContent, DialogTitle, Stack, TextField } from '@mui/material';
import SaveOutlined from '@mui/icons-material/SaveOutlined';
import type { Activity } from '../types';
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
  const [errors, setErrors] = useState<Record<string, string>>({});
  const mutation = useMutation();
  const fields = { ...errors, ...(mutation.error instanceof ApiError ? mutation.error.fields : {}) };
  const submit = () => {
    const body = { name: name.trim(), description: description || null };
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