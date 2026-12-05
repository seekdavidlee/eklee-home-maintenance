import { useState } from 'react';
import { Alert, Button, Stack, Tab, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, Tabs, Typography } from '@mui/material';
import Check from '@mui/icons-material/Check';
import Close from '@mui/icons-material/Close';
import Block from '@mui/icons-material/Block';
import { Confirmation } from '../components/Confirmation';
import { Pagination } from '../components/Pagination';
import { Empty, Failure, Loading } from '../components/States';
import { useRuntime } from '../services/Runtime';
import { useResource } from '../services/useResource';
import type { AccessRequest, RequestStatus } from '../types';

export function Users() {
  const { api } = useRuntime();
  const [status, setStatus] = useState<RequestStatus>('Pending');
  const [query, setQuery] = useState({ page: 1, pageSize: 20 });
  const [revision, setRevision] = useState(0);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState(false);
  const [revoking, setRevoking] = useState<AccessRequest | null>(null);
  const result = useResource(`users:${status}:${query.page}:${query.pageSize}:${revision}`,
    signal => api.listAccessRequests(status, query, signal));

  async function decide(id: number, operation: 'approve' | 'decline') {
    setBusy(true);
    setError(false);
    try {
      await api.decideAccess(id, operation);
      setRevision(value => value + 1);
    } catch {
      setError(true);
    } finally {
      setBusy(false);
    }
  }

  return <Stack spacing={2.5}>
    <Typography variant="h2">Users</Typography>
    <Tabs value={status} onChange={(_event, value: RequestStatus) => { setStatus(value); setQuery(previous => ({ ...previous, page: 1 })); }} aria-label="Access request status">
      <Tab value="Pending" label="Pending" /><Tab value="Approved" label="Approved" /><Tab value="Declined" label="Declined" />
    </Tabs>
    {error && <Alert severity="error">The access request could not be updated.</Alert>}
    {result.loading && <Loading label="Loading users" />}
    {result.error && <Failure error={result.error} retry={result.retry} />}
    {result.data && <>
      {result.data.items.length === 0 ? <Empty title={`No ${status.toLowerCase()} requests`} /> :
        <TableContainer sx={{ bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 1 }}>
          <Table aria-label={`${status} users`} sx={{ minWidth: 650, tableLayout: 'fixed', overflowWrap: 'anywhere' }}>
            <TableHead><TableRow><TableCell>Name</TableCell><TableCell>Address</TableCell><TableCell>Object ID</TableCell><TableCell>Actions</TableCell></TableRow></TableHead>
            <TableBody>{result.data.items.map(request => <TableRow key={request.id}>
              <TableCell>{request.displayName || '-'}</TableCell><TableCell>{request.displayAddress || '-'}</TableCell><TableCell>{request.objectId}</TableCell>
              <TableCell><Stack direction="row" sx={{ flexWrap: 'wrap', gap: 1 }}>
                {status !== 'Approved' && <Button startIcon={<Check />} disabled={busy} onClick={() => { void decide(request.id, 'approve'); }}>Approve</Button>}
                {status === 'Pending' && <Button startIcon={<Close />} disabled={busy} onClick={() => { void decide(request.id, 'decline'); }}>Decline</Button>}
                {status === 'Approved' && <Button startIcon={<Block />} disabled={busy} onClick={() => setRevoking(request)}>Revoke</Button>}
              </Stack></TableCell>
            </TableRow>)}</TableBody>
          </Table>
        </TableContainer>}
      <Pagination data={result.data} pending={busy} change={(page, pageSize) => setQuery({ page, pageSize })} />
    </>}
    {revoking && <Confirmation title="Revoke access" label="Revoke access" icon={<Block />}
      write={() => api.decideAccess(revoking.id, 'revoke')} close={() => setRevoking(null)}
      done={() => { setRevoking(null); setRevision(value => value + 1); }}>
      Revoke access for {revoking.displayName || revoking.objectId}?
    </Confirmation>}
  </Stack>;
}