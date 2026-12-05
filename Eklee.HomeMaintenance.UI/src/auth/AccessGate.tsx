import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { Alert, Box, Button, CircularProgress, Stack, Typography } from '@mui/material';
import Refresh from '@mui/icons-material/Refresh';
import Logout from '@mui/icons-material/Logout';
import type { Api } from '../services/api';
import type { AccessStatus } from '../types';
import { useSession } from './context';
import { AccessContext, AccessVisibilityContext } from './accessContext';

export function AccessGate({ api, children }: { api: Api; children: ReactNode }) {
  const { session, status, interacting } = useSession();
  const [access, setAccess] = useState<AccessStatus | null>(null);
  const [busy, setBusy] = useState(true);
  const [error, setError] = useState(false);
  const [verified, setVerified] = useState(false);

  useEffect(() => {
    if (status !== 'ready') {
      setVerified(false);
      return;
    }
    const controller = new AbortController();
    setBusy(true);
    setError(false);
    api.getAccess(controller.signal).then(result => {
      if (!controller.signal.aborted) { setAccess(result); setVerified(true); }
    }).catch(() => {
      if (!controller.signal.aborted) setError(true);
    }).finally(() => {
      if (!controller.signal.aborted) setBusy(false);
    });
    return () => controller.abort();
  }, [api, status]);

  async function update(submit: boolean) {
    setBusy(true);
    setError(false);
    try {
      setAccess(await (submit ? api.requestAccess() : api.getAccess()));
      setVerified(true);
    } catch {
      setError(true);
    } finally {
      setBusy(false);
    }
  }

  const canEnter = access?.role === 'Admin' || access?.role === 'Member';
  const visible = verified && status === 'ready';
  return <>
    {canEnter && <Box hidden={!visible} inert={!visible}>
      <AccessVisibilityContext.Provider value={visible}>
        <AccessContext.Provider value={access}>{children}</AccessContext.Provider>
      </AccessVisibilityContext.Provider>
    </Box>}
    {(!canEnter || !verified) && <Box component="main" sx={{ width: '100%', maxWidth: 760, mx: 'auto', p: { xs: 2, sm: 3 } }}>
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Typography variant="h1">Request access</Typography>
      {busy && !access && <CircularProgress aria-label="Loading access status" size={24} />}
      {access?.status && <Typography>Status: {access.status}</Typography>}
      {error && <Alert severity="error">Access status is unavailable. Try again.</Alert>}
      <Stack direction="row" sx={{ flexWrap: 'wrap', gap: 1 }}>
        {access && (access.status === null || access.status === 'Revoked') && <Button variant="contained" disabled={busy} onClick={() => { void update(true); }}>Request access</Button>}
        <Button startIcon={<Refresh />} disabled={busy} onClick={() => { void update(false); }}>Refresh status</Button>
        <Button startIcon={<Logout />} disabled={interacting} onClick={() => { void session.interact(true); }}>Sign out</Button>
      </Stack>
    </Stack>
    </Box>}
  </>;
}