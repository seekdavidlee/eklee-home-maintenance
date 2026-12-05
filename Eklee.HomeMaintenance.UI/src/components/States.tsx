import { Alert, Box, Button, Skeleton, Stack, Typography } from '@mui/material';
import InboxOutlined from '@mui/icons-material/InboxOutlined';
import Refresh from '@mui/icons-material/Refresh';
import type { ReactNode } from 'react';
import { Link as RouterLink } from 'react-router-dom';
import ArrowBack from '@mui/icons-material/ArrowBack';

export function Loading({ label = 'Loading records' }: { label?: string }) {
  return <Box role="status" aria-label={label} sx={{ width: '100%' }}>
    <Typography color="text.secondary">{label}</Typography>
    {[1, 2, 3].map(row => <Skeleton key={row} variant="rectangular" height={36} sx={{ my: 1 }} />)}
  </Box>;
}

export function Failure({ error, retry }: { error: Error; retry?: () => void }) {
  return <Alert severity="error" action={retry ? <Button color="inherit" startIcon={<Refresh />} onClick={retry}>Retry</Button> : undefined}>{error.message}</Alert>;
}

export function Empty({ title, action }: { title: string; action?: ReactNode }) {
  return <Stack spacing={2} sx={{ alignItems: 'center', py: 5, textAlign: 'center' }}>
    <InboxOutlined color="primary" sx={{ fontSize: 64 }} />
    <Typography component="h3" variant="h3">{title}</Typography>
    {action}
  </Stack>;
}

export function BackLink({ to, children }: { to: string; children: ReactNode }) {
  return <Button component={RouterLink} to={to} startIcon={<ArrowBack />} sx={{ alignSelf: 'flex-start' }}>{children}</Button>;
}

export function NotFound() {
  return <Stack spacing={2}>
    <Typography variant="h1">Page not found</Typography>
    <Alert severity="warning">The address or record identifier is not valid.</Alert>
    <BackLink to="/activities">Back to activities</BackLink>
  </Stack>;
}