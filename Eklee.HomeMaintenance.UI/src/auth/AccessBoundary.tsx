import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { Alert, Box, Button, Stack, Typography } from '@mui/material';
import Login from '@mui/icons-material/Login';
import Logout from '@mui/icons-material/Logout';
import Refresh from '@mui/icons-material/Refresh';
import { version } from '../../package.json';
import { useSession } from './context';

const states = {
  reauthentication: ['Sign-in required', 'Your session needs attention. Sign in again to continue.'],
  unauthorized: ['Authentication rejected (401)', 'The API did not accept the access token. Sign in again; repeated rejection requires API configuration review.'],
  forbidden: ['Access denied (403)', 'This account is not permitted to access this application.'],
  'auth-error': ['Authentication unavailable', 'Sign-in could not complete. Check the public registration settings and connection, then try again.'],
} as const;

export function AccessBoundary({ children }: { children: ReactNode }) {
  const { session, status, interacting } = useSession();
  const [entered, setEntered] = useState(status === 'ready');
  useEffect(() => { if (status === 'ready') setEntered(true); }, [status]);
  return <Box sx={{ minHeight: '100vh', display: 'flex', flexDirection: 'column' }}>
    {status !== 'ready' && <Stack spacing={2} sx={status === 'signed-out' ? { flex: 1, alignItems: 'center', justifyContent: 'center', p: 2 } : { width: '100%', maxWidth: 760, mx: 'auto', p: { xs: 2, sm: 3 } }}>
      {status === 'signed-out' && <Typography variant="h1">Home Maintenance</Typography>}
      {status !== 'signed-out' && <><Typography variant="h1">{states[status][0]}</Typography>
      <Alert severity="error">{states[status][1]}</Alert></>}
      <Stack direction="row" spacing={1} sx={{ flexWrap: 'wrap', gap: 1 }}>
        {status === 'forbidden' && <Button startIcon={<Refresh />} disabled={interacting} onClick={() => session.setStatus('ready')}>Refresh status</Button>}
        <Button variant="contained" startIcon={<Login />} disabled={interacting} onClick={() => { void session.interact(); }}>{interacting ? 'Opening sign-in...' : status === 'forbidden' ? 'Use another account' : 'Sign in'}</Button>
        {status !== 'signed-out' && <Button startIcon={<Logout />} disabled={interacting} onClick={() => { void session.interact(true); }}>Sign out</Button>}
      </Stack>
    </Stack>}
    {entered && <Box hidden={status !== 'ready'} inert={status !== 'ready'} sx={{ flex: 1 }}>{children}</Box>}
    <Box component="footer" sx={{ mt: 'auto', px: 2, py: 2, textAlign: 'center' }}>
      <Typography variant="body2" color="text.secondary">Version {version}</Typography>
    </Box>
  </Box>;
}