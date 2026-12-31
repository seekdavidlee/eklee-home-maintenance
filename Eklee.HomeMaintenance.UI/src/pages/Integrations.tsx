import { useState } from 'react';
import { Alert, Box, Button, Checkbox, Chip, Dialog, DialogActions, DialogContent, DialogTitle, FormControl, FormControlLabel, FormGroup, FormLabel, IconButton, Stack, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, TextField, Tooltip, Typography } from '@mui/material';
import Add from '@mui/icons-material/Add';
import Block from '@mui/icons-material/Block';
import ContentCopyOutlined from '@mui/icons-material/ContentCopyOutlined';
import EditOutlined from '@mui/icons-material/EditOutlined';
import Remove from '@mui/icons-material/Remove';
import VpnKeyOutlined from '@mui/icons-material/VpnKeyOutlined';
import { Confirmation } from '../components/Confirmation';
import { Pagination } from '../components/Pagination';
import { Empty, Failure, Loading } from '../components/States';
import { usePrivateDialogOpen } from '../auth/accessContext';
import { useRuntime } from '../services/Runtime';
import { useMutation } from '../services/useMutation';
import { useResource } from '../services/useResource';
import type { IntegrationKey } from '../types';

/** Manages integration credentials without retaining their full value in the list. */
export function Integrations() {
  const { api, revision, changed } = useRuntime();
  const [query, setQuery] = useState({ page: 1, pageSize: 20 });
  const [generating, setGenerating] = useState(false);
  const [revoking, setRevoking] = useState<IntegrationKey | null>(null);
  const [editingProxy, setEditingProxy] = useState(false);
  const keys = useResource(`integration-keys:${query.page}:${query.pageSize}:${revision}`,
    signal => api.listIntegrationKeys(query, signal));
  const proxy = useResource(`integration-proxy:${revision}`, signal => api.getIntegrationProxy(signal));

  return <Stack spacing={2}>
    <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 1 }}>
      <Typography variant="h2">Integrations</Typography>
      <Button variant="contained" startIcon={<VpnKeyOutlined />} onClick={() => setGenerating(true)}>Generate key</Button>
    </Stack>
    {proxy.loading && <Loading label="Loading trusted proxy" />}
    {proxy.error && <Failure error={proxy.error} retry={proxy.retry} />}
    {proxy.data && <Stack direction="row" sx={{ alignItems: 'center', flexWrap: 'wrap', gap: 1 }}>
      <Typography sx={{ minWidth: 0, overflowWrap: 'anywhere' }}>Trusted proxy IPs: {proxy.data.trustedProxyIp ?? 'Disabled'}</Typography>
      <Button size="small" startIcon={<EditOutlined />} onClick={() => setEditingProxy(true)}>Edit trusted proxy</Button>
      {editingProxy && <TrustedProxyDialog initialAddresses={proxy.data.trustedProxyIp}
        close={() => setEditingProxy(false)} saved={() => { setEditingProxy(false); changed(); }} />}
    </Stack>}
    {keys.loading && <Loading label="Loading integration keys" />}
    {keys.error && <Failure error={keys.error} retry={keys.retry} />}
    {keys.data && (keys.data.totalCount === 0 ? <Empty title="No integration keys" /> : <>
      <TableContainer sx={{ border: 1, borderColor: 'divider', borderRadius: 1 }}>
        <Table aria-label="Integration keys" size="small" sx={{ minWidth: 650 }}>
          <TableHead><TableRow>
            <TableCell>Integration</TableCell><TableCell>Key prefix</TableCell><TableCell>Read access</TableCell>
            <TableCell>Created</TableCell><TableCell>Status</TableCell><TableCell>Actions</TableCell>
          </TableRow></TableHead>
          <TableBody>{keys.data.items.map(key => <TableRow key={key.id}>
            <TableCell component="th" scope="row" sx={{ maxWidth: 240, overflowWrap: 'anywhere' }}>{key.name}</TableCell>
            <TableCell><code>{key.prefix}</code></TableCell>
            <TableCell>{[key.readActivities && 'Activities', key.readMaintenanceEntries && 'Maintenance Entries'].filter(Boolean).join(', ')}</TableCell>
            <TableCell><time dateTime={key.createdAt}>{new Date(key.createdAt).toLocaleString()}</time></TableCell>
            <TableCell><Chip size="small" label={key.revoked ? 'Revoked' : 'Active'} color={key.revoked ? 'default' : 'success'} /></TableCell>
            <TableCell>{!key.revoked && <Button size="small" color="error" startIcon={<Block />}
              aria-label={`Revoke ${key.name} key (${key.prefix})`} onClick={() => setRevoking(key)}>Revoke</Button>}</TableCell>
          </TableRow>)}</TableBody>
        </Table>
      </TableContainer>
      <Pagination data={keys.data} change={(page, pageSize) => setQuery({ page, pageSize })} />
    </>)}
    {generating && <GenerateKeyDialog close={() => setGenerating(false)} created={() => {
      setQuery(previous => ({ ...previous, page: 1 }));
      changed();
    }} />}
    {revoking && <Confirmation title="Revoke integration key?" label="Revoke key" icon={<Block />}
      write={() => api.revokeIntegrationKey(revoking.id)} close={() => setRevoking(null)}
      done={() => { setRevoking(null); changed(); }}>
      Revoke the {revoking.name} key ({revoking.prefix})? Requests using it will no longer be authorized.
    </Confirmation>}
  </Stack>;
}

function TrustedProxyDialog({ initialAddresses, close, saved }: { initialAddresses: string | null; close: () => void; saved: () => void }) {
  const { api } = useRuntime();
  const visible = usePrivateDialogOpen();
  const save = useMutation();
  const [rows, setRows] = useState(() => initialAddresses?.split(',').map((address, id) => ({ id, address: address.trim() })) ?? []);

  if (!visible) return null;

  return <Dialog open fullWidth maxWidth="sm" aria-labelledby="trusted-proxy-title" onClose={save.pending ? undefined : close}>
    <DialogTitle id="trusted-proxy-title">Edit trusted proxy</DialogTitle>
    <Box component="form" sx={{ display: 'flex', flexDirection: 'column', minHeight: 0 }} onSubmit={event => {
      event.preventDefault();
      const addresses = rows.map(row => row.address.trim()).filter(Boolean).join(',');
      void save.run(() => api.saveIntegrationProxy({ trustedProxyIp: addresses || null }), saved);
    }}>
      <DialogContent>
        <Stack spacing={2}>
          {rows.length === 0 ? <Typography color="text.secondary">No trusted proxy IPs</Typography> :
            <Stack component="ul" aria-label="Trusted proxy IPs" spacing={1.5} sx={{ listStyle: 'none', m: 0, p: 0, pt: 1 }}>
              {rows.map((row, index) => <Stack component="li" key={row.id} direction="row" spacing={1} sx={{ alignItems: 'center' }}>
                <TextField autoFocus={row.address === ''} fullWidth size="small" label={`Proxy IP ${index + 1}`} value={row.address}
                  disabled={save.pending} slotProps={{ htmlInput: { spellCheck: false } }} onChange={event => {
                    const address = event.target.value;
                    setRows(previous => previous.map(item => item.id === row.id ? { ...item, address } : item));
                  }} />
                <Tooltip title={`Remove proxy IP ${index + 1}`}>
                  <IconButton aria-label={`Remove proxy IP ${index + 1}`} disabled={save.pending}
                    onClick={() => setRows(previous => previous.filter(item => item.id !== row.id))}>
                    <Remove />
                  </IconButton>
                </Tooltip>
              </Stack>)}
            </Stack>}
          <Button type="button" startIcon={<Add />} sx={{ alignSelf: 'flex-start' }} disabled={save.pending || rows.length >= 16}
            onClick={() => setRows(previous => [...previous, { id: (previous.at(-1)?.id ?? -1) + 1, address: '' }])}>
            Add IP address
          </Button>
          {save.error && <Failure error={save.error} />}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={close} disabled={save.pending}>Cancel</Button>
        <Button type="submit" variant="contained" disabled={save.pending}>{save.pending ? 'Saving...' : 'Save'}</Button>
      </DialogActions>
    </Box>
  </Dialog>;
}

function GenerateKeyDialog({ close, created }: { close: () => void; created: () => void }) {
  const { api } = useRuntime();
  const visible = usePrivateDialogOpen();
  const create = useMutation();
  const [name, setName] = useState('');
  const [readActivities, setReadActivities] = useState(false);
  const [readMaintenanceEntries, setReadMaintenanceEntries] = useState(false);
  const [secret, setSecret] = useState<string | null>(null);
  const [copyStatus, setCopyStatus] = useState<'copied' | 'failed' | null>(null);

  if (!visible) return null;

  async function copy() {
    if (!secret) return;
    try {
      await navigator.clipboard.writeText(secret);
      setCopyStatus('copied');
    } catch {
      setCopyStatus('failed');
    }
  }

  return <Dialog open fullWidth maxWidth="sm" aria-labelledby="integration-key-title"
    onClose={create.pending || secret !== null ? undefined : close}>
    <DialogTitle id="integration-key-title">{secret === null ? 'Generate integration key' : 'Integration key generated'}</DialogTitle>
    {secret === null ? <form onSubmit={event => {
      event.preventDefault();
      if (!name.trim() || !(readActivities || readMaintenanceEntries)) return;
      void create.run(() => api.createIntegrationKey({ name: name.trim(), readActivities, readMaintenanceEntries }), result => {
        setSecret(result.key);
        created();
      });
    }}>
      <DialogContent>
        <Stack spacing={2}>
          <TextField autoFocus label="Integration name" required fullWidth value={name} disabled={create.pending}
            onChange={event => setName(event.target.value)} slotProps={{ htmlInput: { maxLength: 200 } }} />
          <FormControl component="fieldset" disabled={create.pending}>
            <FormLabel component="legend">Read permissions</FormLabel>
            <FormGroup>
              <FormControlLabel label="Activities" control={<Checkbox checked={readActivities} onChange={event => setReadActivities(event.target.checked)} />} />
              <FormControlLabel label="Maintenance Entries" control={<Checkbox checked={readMaintenanceEntries} onChange={event => setReadMaintenanceEntries(event.target.checked)} />} />
            </FormGroup>
          </FormControl>
          {create.error && <Failure error={create.error} />}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={close} disabled={create.pending}>Cancel</Button>
        <Button type="submit" variant="contained" disabled={create.pending || !name.trim() || !(readActivities || readMaintenanceEntries)}>
          {create.pending ? 'Generating...' : 'Generate key'}
        </Button>
      </DialogActions>
    </form> : <>
      <DialogContent>
        <Stack spacing={2}>
          <Alert severity="warning">Copy and store this key securely. It cannot be retrieved after you close this dialog.</Alert>
          <TextField autoFocus label="Integration key" value={secret} fullWidth multiline
            slotProps={{ input: { readOnly: true }, htmlInput: { spellCheck: false, autoComplete: 'off' } }}
            sx={{ '& textarea': { fontFamily: 'monospace', overflowWrap: 'anywhere' } }} />
          {copyStatus === 'copied' && <Alert severity="success">Key copied.</Alert>}
          {copyStatus === 'failed' && <Alert severity="error">Clipboard unavailable. Select and copy the key manually.</Alert>}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button startIcon={<ContentCopyOutlined />} onClick={() => { void copy(); }}>Copy key</Button>
        <Button variant="contained" onClick={close}>Done</Button>
      </DialogActions>
    </>}
  </Dialog>;
}