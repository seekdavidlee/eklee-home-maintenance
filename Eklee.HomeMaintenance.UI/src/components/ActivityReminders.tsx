import { useState } from 'react';
import { Alert, Button, Dialog, DialogActions, DialogContent, DialogTitle, IconButton, MenuItem, Stack, TextField, Tooltip, Typography } from '@mui/material';
import Add from '@mui/icons-material/Add';
import DeleteOutline from '@mui/icons-material/DeleteOutlined';
import EditOutlined from '@mui/icons-material/EditOutlined';
import { useRuntime } from '../services/Runtime';
import { useResource } from '../services/useResource';
import type { ActivityReminder } from '../types';
import { Confirmation } from './Confirmation';
import { Empty, Failure, Loading } from './States';

const zones = { 'America/New_York': 'US Eastern', 'America/Chicago': 'US Central', 'America/Los_Angeles': 'US Pacific' };
const hours = Array.from({ length: 24 }, (_, hour) => `${String(hour).padStart(2, '0')}:00`);
const initial = { id: null, days: '0', hour: 9, zone: 'America/New_York' };
const deliveryLabels = { Claimed: 'Delivery in progress or uncertain', Sent: 'Sent', Retry: 'Delivery failed (temporary error)', Failed: 'Delivery failed' };

export function ActivityReminders({ activityId }: { activityId: number }) {
  const { api } = useRuntime();
  const result = useResource(`reminders:${activityId}`, signal => api.listReminders(activityId, signal));
  const [form, setForm] = useState<(Omit<typeof initial, 'id'> & { id: number | null }) | null>(null);
  const [removing, setRemoving] = useState<ActivityReminder | null>(null);
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);

  function open(reminder?: ActivityReminder) {
    setFailed(false);
    setForm(reminder ? { id: reminder.id, days: String(reminder.daysBefore), hour: reminder.localHour, zone: reminder.timeZone } : initial);
  }

  async function save() {
    if (!form) return;
    const daysBefore = Number(form.days);
    if (!/^\d+$/.test(form.days) || !Number.isInteger(daysBefore) || daysBefore > 2147483647) return;
    setBusy(true);
    setFailed(false);
    try {
      await api.saveReminder(activityId, form.id, { daysBefore, localHour: form.hour, timeZone: form.zone });
      setForm(null);
      result.retry();
    } catch {
      setFailed(true);
      result.retry();
    } finally {
      setBusy(false);
    }
  }

  return <Stack component="section" aria-label="Email reminders" spacing={1}>
    <Stack direction="row" sx={{ justifyContent: 'space-between', flexWrap: 'wrap', gap: 1 }}>
      <Typography variant="h2">Email reminders</Typography>
      {result.data && <Button startIcon={<Add />} disabled={result.data.length >= 5} onClick={() => open()}>Add reminder</Button>}
    </Stack>
    {result.loading && <Loading label="Loading reminders" />}
    {result.error && <Failure error={result.error} retry={result.retry} />}
    {result.data?.length === 0 && <Empty title="No email reminders" />}
    {result.data?.map(reminder => <Stack key={reminder.id} direction="row" sx={{ alignItems: 'center', flexWrap: 'wrap', gap: 1 }}>
      <Stack sx={{ flex: 1, minWidth: 0 }}>
        <Typography>{reminder.daysBefore === 0 ? 'On the due date' : `${reminder.daysBefore} days before`} · {hours[reminder.localHour]} {zones[reminder.timeZone as keyof typeof zones]}</Typography>
        {reminder.delivery && <Typography variant="body2" color="text.secondary">{deliveryLabels[reminder.delivery.state]} · Due {reminder.delivery.dueDate}</Typography>}
      </Stack>
      <Tooltip title={reminder.delivery ? 'Reminders with delivery attempts cannot be edited' : 'Edit reminder'}><span><IconButton aria-label="Edit reminder" disabled={!!reminder.delivery} onClick={() => open(reminder)}><EditOutlined /></IconButton></span></Tooltip>
      <Tooltip title="Remove reminder"><IconButton aria-label="Remove reminder" onClick={() => setRemoving(reminder)}><DeleteOutline /></IconButton></Tooltip>
    </Stack>)}
    {form && <Dialog open onClose={busy ? undefined : () => setForm(null)} aria-labelledby="reminder-title" fullWidth maxWidth="xs">
      <DialogTitle id="reminder-title">{form.id === null ? 'Add reminder' : 'Edit reminder'}</DialogTitle>
      <Stack component="form" onSubmit={event => { event.preventDefault(); void save(); }}>
        <DialogContent><Stack spacing={2} sx={{ pt: 1 }}>
          {failed && <Alert severity="error">The reminder could not be saved. Check its delivery status and SMTP settings.</Alert>}
          <TextField required type="number" label="Days before due date" value={form.days} disabled={busy} slotProps={{ htmlInput: { min: 0, max: 2147483647, step: 1 } }} onChange={event => setForm({ ...form, days: event.target.value })} />
          <TextField select label="Local send hour" value={form.hour} disabled={busy} onChange={event => setForm({ ...form, hour: Number(event.target.value) })}>
            {hours.map((label, hour) => <MenuItem value={hour} key={label}>{label}</MenuItem>)}
          </TextField>
          <TextField select label="Time zone" value={form.zone} disabled={busy} onChange={event => setForm({ ...form, zone: event.target.value })}>
            {Object.entries(zones).map(([zone, label]) => <MenuItem key={zone} value={zone}>{label}</MenuItem>)}
          </TextField>
        </Stack></DialogContent>
        <DialogActions><Button disabled={busy} onClick={() => setForm(null)}>Cancel</Button><Button variant="contained" type="submit" disabled={busy}>Save reminder</Button></DialogActions>
      </Stack>
    </Dialog>}
    {removing && <Confirmation title="Remove reminder" label="Remove reminder" icon={<DeleteOutline />} write={() => api.deleteReminder(activityId, removing.id)}
      close={() => setRemoving(null)} done={() => { setRemoving(null); result.retry(); }}>Remove this email reminder?</Confirmation>}
  </Stack>;
}