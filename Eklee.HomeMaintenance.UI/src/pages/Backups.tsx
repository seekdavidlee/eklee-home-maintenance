import { useState } from 'react';
import { Alert, Button, IconButton, Stack, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, TextField, Tooltip, Typography } from '@mui/material';
import BackupOutlined from '@mui/icons-material/BackupOutlined';
import DeleteOutline from '@mui/icons-material/DeleteOutlined';
import RefreshOutlined from '@mui/icons-material/RefreshOutlined';
import RestoreOutlined from '@mui/icons-material/RestoreOutlined';
import { Confirmation } from '../components/Confirmation';
import { Empty, Failure, Loading } from '../components/States';
import { useMutation } from '../services/useMutation';
import { useResource } from '../services/useResource';
import { useRuntime } from '../services/Runtime';
import type { DatabaseBackup } from '../types';

export function Backups() {
  const { api, changed, revision } = useRuntime();
  const backups = useResource(`backups:${revision}`, api.listBackups);
  const sas = useResource(`backup-sas:${revision}`, api.getBackupSas);
  const create = useMutation();
  const saveSas = useMutation();
  const [selected, setSelected] = useState<{ backup: DatabaseBackup; action: 'restore' | 'delete' } | null>(null);
  const [message, setMessage] = useState('');
  const [connectionString, setConnectionString] = useState<string | null>(null);
  const [removeSas, setRemoveSas] = useState(false);
  const changingTarget = connectionString !== null || removeSas;

  return <Stack spacing={2}>
    <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 1 }}>
      <Typography variant="h2">Backups</Typography>
      <Stack direction="row" spacing={1}>
        <Tooltip title="Refresh backups"><span><IconButton aria-label="Refresh backups" disabled={backups.loading || create.pending} onClick={backups.retry}><RefreshOutlined /></IconButton></span></Tooltip>
        <Button variant="contained" startIcon={<BackupOutlined />} disabled={create.pending || selected !== null || changingTarget}
          onClick={() => { setMessage(''); void create.run(api.createBackup, () => { setMessage('Backup created.'); changed(); }); }}>
          {create.pending ? 'Creating...' : 'Create backup'}
        </Button>
      </Stack>
    </Stack>
    {message && <Alert severity="success">{message}</Alert>}
    <Stack spacing={1} component="section" aria-labelledby="backup-destination">
      <Typography id="backup-destination" variant="h3">Backup destination</Typography>
      {sas.loading && <Loading label="Loading backup destination" />}
      {sas.error && <Failure error={sas.error} retry={sas.retry} />}
      {sas.data && <Typography variant="body2" sx={{ overflowWrap: 'anywhere' }}>
        {sas.data.configured ? (sas.data.containerUrl ?? 'SAS configured, but settings are unavailable.') : 'Default Azure credentials'}
      </Typography>}
      {connectionString !== null ? <Stack spacing={1} component="form" onSubmit={event => {
        event.preventDefault();
        if (!connectionString.trim()) return;
        void saveSas.run(() => api.saveBackupSas(connectionString.trim()), () => {
          setConnectionString(null);
          setMessage('Backup SAS saved.');
          changed();
        });
      }}>
        <TextField label="SAS connection string" type="password" autoComplete="off" value={connectionString}
          onChange={event => setConnectionString(event.target.value)} disabled={saveSas.pending}
          slotProps={{ htmlInput: { maxLength: 4096, spellCheck: false } }} required />
        {saveSas.error && <Failure error={saveSas.error} />}
        <Stack direction="row" spacing={1}>
          <Button type="submit" variant="contained" disabled={!connectionString.trim() || saveSas.pending}>Save SAS</Button>
          <Button disabled={saveSas.pending} onClick={() => setConnectionString(null)}>Cancel</Button>
        </Stack>
      </Stack> : sas.data && <Stack direction="row" spacing={1} sx={{ flexWrap: 'wrap' }}>
        <Button variant="outlined" disabled={create.pending || selected !== null || removeSas}
          onClick={() => { setMessage(''); setConnectionString(''); }}>
          {sas.data.configured ? 'Replace SAS' : 'Add SAS'}
        </Button>
        {sas.data.configured && <Button color="error" disabled={create.pending || selected !== null || removeSas}
          onClick={() => { setMessage(''); setRemoveSas(true); }}>Remove SAS</Button>}
      </Stack>}
    </Stack>
    {backups.loading && <Loading label="Loading backups" />}
    {backups.error && <Failure error={backups.error} retry={backups.retry} />}
    {create.error && <Failure error={create.error} />}
    {backups.data && (backups.data.length === 0 ? <Empty title="No backups yet" /> : <TableContainer sx={{ border: 1, borderColor: 'divider', borderRadius: 1 }}>
      <Table aria-label="Database backups" size="small">
        <TableHead><TableRow><TableCell>Created</TableCell><TableCell>Type</TableCell><TableCell>Size</TableCell><TableCell>Actions</TableCell></TableRow></TableHead>
        <TableBody>{backups.data.map(backup => <TableRow key={backup.id}>
          <TableCell>{new Date(backup.createdAt).toLocaleString()}</TableCell>
          <TableCell>{backup.kind === 'rollback' ? 'Before restore' : 'Manual'}</TableCell>
          <TableCell>{(backup.size / 1024).toFixed(1)} KB</TableCell>
          <TableCell><Stack direction="row" sx={{ alignItems: 'center' }}>
            {backup.isVersionCompatible ? (
              <Button size="small" startIcon={<RestoreOutlined />} disabled={create.pending || changingTarget} onClick={() => { setMessage(''); setSelected({ backup, action: 'restore' }); }}>Restore</Button>
            ) : (
              <Typography variant="body2" color="text.secondary">
                {backup.restoreSeries ? `Restore on ${backup.restoreSeries}.x` : 'Restore version unknown'}
              </Typography>
            )}
            {sas.data?.canDelete && <Tooltip title="Delete backup"><span><IconButton aria-label="Delete backup" size="small" disabled={create.pending || changingTarget} onClick={() => { setMessage(''); setSelected({ backup, action: 'delete' }); }}><DeleteOutline /></IconButton></span></Tooltip>}
          </Stack></TableCell>
        </TableRow>)}</TableBody>
      </Table>
    </TableContainer>)}
    {selected?.action === 'restore' && <Confirmation title="Restore this backup?" label="Restore backup" icon={<RestoreOutlined />}
      write={() => api.restoreBackup(selected.backup.id)} done={() => { setSelected(null); setMessage('Backup restored.'); changed(true); }} close={() => setSelected(null)}>
      Current data will be replaced. A backup of the current database will be saved before restoring.
      Integration keys must be generated again after the restore.
    </Confirmation>}
    {selected?.action === 'delete' && <Confirmation title="Delete this backup?" label="Delete backup" icon={<DeleteOutline />}
      write={() => api.deleteBackup(selected.backup.id)} done={() => { setSelected(null); setMessage('Backup deleted.'); changed(); }} close={() => setSelected(null)}>
      Delete the {selected.backup.kind === 'rollback' ? 'Before restore' : 'Manual'} backup from {new Date(selected.backup.createdAt).toLocaleString()}? This action cannot be undone.
    </Confirmation>}
    {removeSas && <Confirmation title="Remove backup SAS?" label="Remove SAS" icon={<DeleteOutline />}
      write={api.removeBackupSas} done={() => { setRemoveSas(false); setMessage('Backup SAS removed.'); changed(); }} close={() => setRemoveSas(false)}>
      Backups will use the default Azure credentials. Existing blobs will not be deleted.
    </Confirmation>}
  </Stack>;
}