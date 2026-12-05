import { useState } from 'react';
import { Alert, Button, Stack, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, TextField, Typography } from '@mui/material';
import PlayArrowOutlined from '@mui/icons-material/PlayArrowOutlined';
import SaveOutlined from '@mui/icons-material/SaveOutlined';
import { Pagination } from '../components/Pagination';
import { Empty, Failure, Loading } from '../components/States';
import { useRuntime } from '../services/Runtime';
import { useResource } from '../services/useResource';
import type { SmtpSettings } from '../types';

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
  const [settings, setSettings] = useState(saved ?? { username: '', sender: '', recipient: '', port: 587 });
  const [port, setPort] = useState(String(saved?.port ?? 587));
  const [configured, setConfigured] = useState(saved !== null);
  const [secret, setSecret] = useState('');
  const [busy, setBusy] = useState(false);
  const [status, setStatus] = useState<'saved' | 'failed' | null>(null);
  const tooManyRecipients = settings.recipient.split(',').length > 5;
  const invalidPort = port.trim() === '' || !Number.isInteger(Number(port)) || Number(port) < 1 || Number(port) > 65535;

  async function save() {
    if (tooManyRecipients || invalidPort) return;
    setBusy(true);
    setStatus(null);
    try {
      const updated = await api.saveSmtp({ ...settings, port: Number(port), ...(secret ? { secret } : {}) });
      setSettings(updated);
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
    <TextField required label="SMTP username" autoComplete="off" value={settings.username} disabled={busy} onChange={event => setSettings({ ...settings, username: event.target.value })} />
    <TextField required type="number" label="SMTP server port" value={port} disabled={busy}
      slotProps={{ htmlInput: { min: 1, max: 65535, step: 1 } }} error={invalidPort}
      helperText={invalidPort ? 'Enter a whole number from 1 to 65535.' : undefined} onChange={event => setPort(event.target.value)} />
    <TextField required type="email" label="Sender email" value={settings.sender} disabled={busy} onChange={event => setSettings({ ...settings, sender: event.target.value })} />
    <TextField required type="email" label="Recipient emails" slotProps={{ htmlInput: { multiple: true } }}
      helperText={tooManyRecipients ? 'Enter no more than five email addresses.' : 'Up to five addresses, separated by commas.'}
      error={tooManyRecipients} value={settings.recipient} disabled={busy} onChange={event => setSettings({ ...settings, recipient: event.target.value })} />
    <TextField required={!configured} type="password" label={configured ? 'Replacement secret (optional)' : 'SMTP secret'} autoComplete="new-password" value={secret} disabled={busy} onChange={event => setSecret(event.target.value)} />
    <Button type="submit" startIcon={<SaveOutlined />} variant="outlined" loading={busy} sx={{ alignSelf: 'flex-start' }}>Save SMTP settings</Button>
  </Stack>;
}