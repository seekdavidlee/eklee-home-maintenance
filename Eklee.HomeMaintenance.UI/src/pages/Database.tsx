import { useState } from 'react';
import { Button, IconButton, Stack, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, Tooltip, Typography } from '@mui/material';
import RefreshOutlined from '@mui/icons-material/RefreshOutlined';
import UndoOutlined from '@mui/icons-material/UndoOutlined';
import UploadOutlined from '@mui/icons-material/UploadOutlined';
import { Confirmation } from '../components/Confirmation';
import { Empty, Failure, Loading } from '../components/States';
import { useMutation } from '../services/useMutation';
import { useResource } from '../services/useResource';
import { useRuntime } from '../services/Runtime';

export function Database() {
  const { api, changed, revision } = useRuntime();
  const result = useResource(`migrations:${revision}`, api.getMigrations);
  const push = useMutation();
  const [rollback, setRollback] = useState<string | null>(null);
  const status = result.data;
  const pushVersion = status?.pushVersion;
  const pushButton = pushVersion && <Button size="small" startIcon={<UploadOutlined />} disabled={push.pending}
    onClick={() => { void push.run(() => api.changeMigration(pushVersion, 'push'), () => changed(true)); }}>
    Push {pushVersion}
  </Button>;

  return <Stack spacing={2}>
    <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
      <Typography variant="h2">Database</Typography>
      <Tooltip title="Refresh migrations"><span><IconButton aria-label="Refresh migrations" disabled={result.loading || push.pending || rollback !== null}
        onClick={result.retry}><RefreshOutlined /></IconButton></span></Tooltip>
    </Stack>
    {result.loading && <Loading label="Loading migrations" />}
    {result.error && <Failure error={result.error} retry={result.retry} />}
    {push.error && <Failure error={push.error} />}
    {status && (status.applied.length ? <TableContainer sx={{ border: 1, borderColor: 'divider', borderRadius: 1 }}>
      <Table aria-label="Applied migrations" size="small">
        <TableHead><TableRow><TableCell>Migration timestamp</TableCell><TableCell>Actions</TableCell></TableRow></TableHead>
        <TableBody>{[...status.applied].reverse().map(version => <TableRow key={version}>
          <TableCell component="th" scope="row" sx={{ fontVariantNumeric: 'tabular-nums' }}>{version}</TableCell>
          <TableCell>{version === status.rollbackVersion && <Stack direction="row" sx={{ flexWrap: 'wrap', gap: 1 }}>
            <Button size="small" color="error" startIcon={<UndoOutlined />} disabled={push.pending} onClick={() => setRollback(version)}>Rollback</Button>
            {pushButton}
          </Stack>}</TableCell>
        </TableRow>)}</TableBody>
      </Table>
    </TableContainer> : <Stack sx={{ alignItems: 'flex-start' }} spacing={1}>
      <Empty title="No applied migrations" />
      {pushButton}
    </Stack>)}
    {rollback && <Confirmation title={`Roll back migration ${rollback}?`} label="Confirm rollback" icon={<UndoOutlined />}
      write={() => api.changeMigration(rollback, 'rollback')} done={() => { setRollback(null); changed(true); }} close={() => setRollback(null)}>
      This can permanently delete data and make parts of the app unavailable. Pushing the migration again will not restore deleted data.
    </Confirmation>}
  </Stack>;
}