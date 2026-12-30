import { useState } from 'react';
import { Alert, Button, FormControlLabel, IconButton, MenuItem, Stack, Switch, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, TextField, Tooltip, Typography } from '@mui/material';
import AddOutlined from '@mui/icons-material/AddOutlined';
import DeleteOutline from '@mui/icons-material/DeleteOutlined';
import PlayArrowOutlined from '@mui/icons-material/PlayArrowOutlined';
import SaveOutlined from '@mui/icons-material/SaveOutlined';
import { Pagination } from '../components/Pagination';
import { Empty, Failure, Loading } from '../components/States';
import { useRuntime } from '../services/Runtime';
import { useResource } from '../services/useResource';
import type { ReminderSchedulerRequest, SchedulerCadence, SmtpSettings } from '../types';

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
      <Button variant="contained" startIcon={<PlayArrowOutlined />} loading={busy} onClick={() => { void trigger(); }}>Trigger now</Button>
    </Stack>
    <SchedulerControl />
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
  const { api } = useRuntime();
  const scheduler = useResource('scheduler', api.getScheduler, true);
  const [saving, setSaving] = useState(false);
  const [failed, setFailed] = useState(false);
  const [draft, setDraft] = useState<{ interval: string; unit: SchedulerCadence['unit'] }>();
  const saved = scheduler.data;
  const interval = draft?.interval ?? (saved ? String(saved.interval) : '');
  const unit = draft?.unit ?? saved?.unit ?? 'minutes';
  const max = unit === 'hours' ? 12 : 720;
  const invalid = interval.trim() === '' || !Number.isInteger(Number(interval)) || Number(interval) < 1 || Number(interval) > max;
  const busy = saving || scheduler.loading || !!scheduler.error;

  async function save(request: ReminderSchedulerRequest) {
    setSaving(true);
    setFailed(false);
    try {
      await api.saveScheduler(request);
      if (request.interval !== undefined) setDraft(undefined);
    } catch {
      setFailed(true);
    } finally {
      scheduler.retry();
      setSaving(false);
    }
  }

  return <Stack component="section" aria-label="Automatic reminder scheduling" spacing={1}>
    {failed && <Alert severity="error">The scheduler change could not be confirmed.</Alert>}
    {scheduler.error && <Failure error={scheduler.error} retry={scheduler.retry} />}
    {scheduler.loading && !scheduler.data && <Loading label="Loading scheduler status" />}
    {saved && <>
      <FormControlLabel label="In-container scheduler" control={<Switch
        checked={saved.enabled} disabled={busy}
        onChange={event => { void save({ enabled: event.target.checked }); }} slotProps={{ input: { role: 'switch' } }} />} />
      <Stack component="form" direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'flex-start' } }}
        onSubmit={event => {
          event.preventDefault();
          if (!busy && !invalid && draft) void save({ enabled: saved.enabled, interval: Number(interval), unit });
        }}>
        <TextField required type="number" size="small" label="Check interval" value={interval} disabled={busy}
          slotProps={{ htmlInput: { min: 1, max, step: 1 } }} error={invalid}
          helperText={invalid ? `Enter a whole number from 1 to ${max}.` : undefined}
          onChange={event => { setFailed(false); setDraft({ interval: event.target.value, unit }); }} />
        <TextField select size="small" label="Interval unit" value={unit} disabled={busy} sx={{ minWidth: 120 }}
          onChange={event => { setFailed(false); setDraft({ interval, unit: event.target.value === 'hours' ? 'hours' : 'minutes' }); }}>
          <MenuItem value="minutes">Minutes</MenuItem>
          <MenuItem value="hours">Hours</MenuItem>
        </TextField>
        <Button type="submit" variant="outlined" startIcon={<SaveOutlined />} disabled={busy || invalid || !draft}>Save interval</Button>
      </Stack>
    </>}
  </Stack>;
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