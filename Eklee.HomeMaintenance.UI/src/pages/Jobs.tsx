import { useState } from 'react';
import { Alert, Button, Dialog, DialogActions, DialogContent, DialogTitle, FormControlLabel, IconButton, MenuItem, Stack, Switch, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, TextField, Tooltip, Typography } from '@mui/material';
import AddOutlined from '@mui/icons-material/AddOutlined';
import DeleteOutline from '@mui/icons-material/DeleteOutlined';
import EditOutlined from '@mui/icons-material/EditOutlined';
import PlayArrowOutlined from '@mui/icons-material/PlayArrowOutlined';
import SaveOutlined from '@mui/icons-material/SaveOutlined';
import SettingsOutlined from '@mui/icons-material/SettingsOutlined';
import { usePrivateDialogOpen } from '../auth/accessContext';
import { Pagination } from '../components/Pagination';
import { Empty, Failure, Loading } from '../components/States';
import { useRuntime } from '../services/Runtime';
import { useResource } from '../services/useResource';
import type { SchedulerCadence, SmtpSettings } from '../types';

export function Jobs() {
  const { api } = useRuntime();
  const [query, setQuery] = useState({ page: 1, pageSize: 20 });
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const result = useResource(`jobs:${query.page}:${query.pageSize}`, signal => api.listJobs(query, signal));

  async function trigger() {
    setBusy(true);
    setFailed(false);
    try {
      await api.triggerJobs();
    } catch {
      setFailed(true);
    } finally {
      setQuery(previous => ({ ...previous, page: 1 }));
      result.retry();
      setBusy(false);
    }
  }

  return <Stack spacing={2.5}>
    <Stack direction="row" sx={{ justifyContent: 'space-between', flexWrap: 'wrap', gap: 1 }}>
      <Typography variant="h2">Jobs</Typography>
      <Stack direction="row" sx={{ flexWrap: 'wrap', gap: 1 }}>
        <SchedulerControl />
        <Button variant="contained" startIcon={<PlayArrowOutlined />} loading={busy} onClick={() => { void trigger(); }}>Trigger now</Button>
      </Stack>
    </Stack>
    {failed && <Alert severity="error">The job run could not be confirmed.</Alert>}
    {result.loading && <Loading label="Loading job history" />}
    {result.error && <Failure error={result.error} retry={result.retry} />}
    {result.data && <>
      {result.data.items.length ? <TableContainer sx={{ border: 1, borderColor: 'divider', borderRadius: 1 }}>
        <Table aria-label="Job history" size="small" sx={{ minWidth: 700 }}>
          <TableHead><TableRow>{['Job', 'Trigger', 'Started', 'Finished', 'Status', 'Outcome'].map(label => <TableCell key={label}>{label}</TableCell>)}</TableRow></TableHead>
          <TableBody>{result.data.items.map(job => <TableRow key={job.id}>
            <TableCell>{job.name}</TableCell><TableCell>{job.trigger}</TableCell>
            <TableCell><time dateTime={job.startedAt}>{new Date(job.startedAt).toLocaleString()}</time></TableCell>
            <TableCell>{job.finishedAt ? <time dateTime={job.finishedAt}>{new Date(job.finishedAt).toLocaleString()}</time> : '-'}</TableCell>
            <TableCell>{job.status}</TableCell><TableCell sx={{ overflowWrap: 'anywhere' }}>{job.outcome ?? '-'}</TableCell>
          </TableRow>)}</TableBody>
        </Table>
      </TableContainer> : <Empty title="No job executions" />}
      <Pagination data={result.data} pending={busy} change={(page, pageSize) => setQuery({ page, pageSize })} />
    </>}
  </Stack>;
}

function SchedulerControl() {
  const [open, setOpen] = useState(false);
  const canShowDialog = usePrivateDialogOpen();
  return <>
    <Button variant="outlined" startIcon={<SettingsOutlined />} onClick={() => setOpen(true)}>Scheduler settings</Button>
    {open && <SchedulerDialog open={canShowDialog} close={() => setOpen(false)} />}
  </>;
}

function SchedulerDialog({ open, close }: { open: boolean; close: () => void }) {
  const { api } = useRuntime();
  const scheduler = useResource('scheduler', api.getScheduler);
  const [saving, setSaving] = useState(false);
  const [failed, setFailed] = useState(false);
  const [draft, setDraft] = useState<{ enabled: boolean; interval: string; unit: SchedulerCadence['unit'] }>();
  const saved = scheduler.data;
  const interval = Number(draft?.interval);
  const max = draft?.unit === 'hours' ? 12 : 720;
  const invalid = !Number.isInteger(interval) || interval < 1 || interval > max;
  const busy = saving || scheduler.loading || !!scheduler.error;
  const changed = draft && saved && (draft.enabled !== saved.enabled || interval !== saved.interval || draft.unit !== saved.unit);

  function cancelEdit() {
    setDraft(undefined);
    setFailed(false);
  }

  async function save() {
    if (!draft || busy || invalid || !changed) return;
    setSaving(true);
    setFailed(false);
    try {
      await api.saveScheduler({ enabled: draft.enabled, interval, unit: draft.unit });
      setDraft(undefined);
      scheduler.retry();
    } catch {
      setFailed(true);
    } finally {
      setSaving(false);
    }
  }

  return <Dialog open={open} onClose={() => {
    if (!saving) {
      if (draft) cancelEdit();
      else close();
    }
  }} fullWidth maxWidth="xs" aria-labelledby="scheduler-dialog-title">
    <DialogTitle id="scheduler-dialog-title">Scheduler settings</DialogTitle>
    <form onSubmit={event => { event.preventDefault(); void save(); }}>
      <DialogContent>
        <Stack spacing={2}>
          {failed && <Alert severity="error">The scheduler change could not be confirmed.</Alert>}
          {scheduler.error && <Failure error={scheduler.error} retry={scheduler.retry} />}
          {scheduler.loading && <Loading label="Loading scheduler status" />}
          {draft ? <>
            <FormControlLabel label="In-container scheduler" control={<Switch checked={draft.enabled} disabled={busy}
              onChange={event => setDraft({ ...draft, enabled: event.target.checked })} slotProps={{ input: { role: 'switch' } }} />} />
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
              <TextField required fullWidth type="number" size="small" label="Check interval" value={draft.interval} disabled={busy}
                slotProps={{ htmlInput: { min: 1, max, step: 1 } }} error={invalid}
                helperText={invalid ? `Enter a whole number from 1 to ${max}.` : undefined}
                onChange={event => setDraft({ ...draft, interval: event.target.value })} />
              <TextField select size="small" label="Interval unit" value={draft.unit} disabled={busy} sx={{ minWidth: 120 }}
                onChange={event => setDraft({ ...draft, unit: event.target.value === 'hours' ? 'hours' : 'minutes' })}>
                <MenuItem value="minutes">Minutes</MenuItem>
                <MenuItem value="hours">Hours</MenuItem>
              </TextField>
            </Stack>
          </> : saved && <>
            <Typography>In-container scheduler: {saved.enabled ? 'Enabled' : 'Disabled'}</Typography>
            <Typography>Check interval: {saved.interval} {saved.interval === 1 ? saved.unit.slice(0, -1) : saved.unit}</Typography>
          </>}
        </Stack>
      </DialogContent>
      <DialogActions>
        {draft ? <>
          <Button type="button" disabled={saving} onClick={cancelEdit}>Cancel</Button>
          <Button type="submit" variant="contained" startIcon={<SaveOutlined />} loading={saving} disabled={busy || invalid || !changed}>Save</Button>
        </> : <>
          <Button type="button" onClick={close}>Close</Button>
          {saved && <Button type="button" variant="contained" startIcon={<EditOutlined />} disabled={busy}
            onClick={() => setDraft({ enabled: saved.enabled, interval: String(saved.interval), unit: saved.unit })}>Edit</Button>}
        </>}
      </DialogActions>
    </form>
  </Dialog>;
}

export function SmtpSettingsPanel() {
  const { api } = useRuntime();
  const settings = useResource('smtp', api.getSmtp);
  return <Stack component="section" aria-label="SMTP settings" spacing={1.5}>
    <Typography variant="h2">SMTP settings</Typography>
    {settings.loading && <Loading label="Loading SMTP settings" />}
    {settings.error && <Failure error={settings.error} retry={settings.retry} />}
    {settings.data !== undefined && <SmtpForm saved={settings.data} />}
  </Stack>;
}

function SmtpForm({ saved }: { saved: SmtpSettings | null }) {
  const { api, changed } = useRuntime();
  const [settings, setSettings] = useState(saved ?? { server: '', username: '', sender: '', recipient: '', port: 587 });
  const [recipients, setRecipients] = useState(() => (saved?.recipient ?? '').split(',').map(recipient => recipient.trim()));
  const [port, setPort] = useState(String(saved?.port ?? 587));
  const [configured, setConfigured] = useState(saved !== null);
  const [secret, setSecret] = useState('');
  const [busy, setBusy] = useState(false);
  const [status, setStatus] = useState<'saved' | 'failed' | null>(null);
  const invalidPort = port.trim() === '' || !Number.isInteger(Number(port)) || Number(port) < 1 || Number(port) > 65535;

  async function save() {
    if (recipients.length > 5 || invalidPort) return;
    setBusy(true);
    setStatus(null);
    try {
      const updated = await api.saveSmtp({ ...settings, recipient: recipients.map(recipient => recipient.trim()).join(','), port: Number(port), ...(secret ? { secret } : {}) });
      setSettings(updated);
      setRecipients(updated.recipient.split(',').map(recipient => recipient.trim()));
      setPort(String(updated.port));
      setConfigured(true);
      setSecret('');
      setStatus('saved');
      changed();
    } catch {
      setStatus('failed');
    } finally {
      setBusy(false);
    }
  }

  return <Stack component="form" spacing={1.5} onSubmit={event => { event.preventDefault(); void save(); }} sx={{ maxWidth: 480 }}>
    {status === 'saved' && <Alert severity="success">SMTP settings saved.</Alert>}
    {status === 'failed' && <Alert severity="error">SMTP settings could not be saved.</Alert>}
    <TextField required label="SMTP server" value={settings.server} disabled={busy}
      slotProps={{ htmlInput: { maxLength: 253 } }} onChange={event => setSettings({ ...settings, server: event.target.value })} />
    <TextField required label="SMTP username" autoComplete="off" value={settings.username} disabled={busy} onChange={event => setSettings({ ...settings, username: event.target.value })} />
    <TextField required type="number" label="SMTP server port" value={port} disabled={busy}
      slotProps={{ htmlInput: { min: 1, max: 65535, step: 1 } }} error={invalidPort}
      helperText={invalidPort ? 'Enter a whole number from 1 to 65535.' : undefined} onChange={event => setPort(event.target.value)} />
    <TextField required type="email" label="Sender email" value={settings.sender} disabled={busy} onChange={event => setSettings({ ...settings, sender: event.target.value })} />
    {recipients.map((recipient, index) => <Stack key={index} direction="row" spacing={1} sx={{ alignItems: 'center' }}>
      <TextField required fullWidth type="email" label={`Recipient email ${index + 1}`} value={recipient} disabled={busy}
        onChange={event => setRecipients(recipients.map((value, recipientIndex) => recipientIndex === index ? event.target.value : value))} />
      <Tooltip title={`Remove recipient email ${index + 1}`}>
        <span><IconButton aria-label={`Remove recipient email ${index + 1}`} disabled={busy || recipients.length === 1}
          onClick={() => setRecipients(recipients.filter((_, recipientIndex) => recipientIndex !== index))}><DeleteOutline /></IconButton></span>
      </Tooltip>
    </Stack>)}
    <Tooltip title="Add recipient email">
      <span><IconButton aria-label="Add recipient email" disabled={busy || recipients.length >= 5}
        onClick={() => setRecipients([...recipients, ''])}><AddOutlined /></IconButton></span>
    </Tooltip>
    <TextField required={!configured} type="password" label={configured ? 'Replacement secret (optional)' : 'SMTP secret'} autoComplete="new-password" value={secret} disabled={busy} onChange={event => setSecret(event.target.value)} />
    <Button type="submit" startIcon={<SaveOutlined />} variant="outlined" loading={busy} sx={{ alignSelf: 'flex-start' }}>Save SMTP settings</Button>
  </Stack>;
}