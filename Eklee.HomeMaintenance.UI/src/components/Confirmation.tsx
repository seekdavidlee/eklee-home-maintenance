import { Button, Dialog, DialogActions, DialogContent, DialogContentText, DialogTitle } from '@mui/material';
import type { ReactNode } from 'react';
import { useMutation } from '../services/useMutation';
import { Failure } from './States';
import { usePrivateDialogOpen } from '../auth/accessContext';

export function Confirmation({ title, children, label, icon, write, done, close }: {
  title: string;
  children: ReactNode;
  label: string;
  icon: ReactNode;
  write: () => Promise<void>;
  done: () => void;
  close: () => void;
}) {
  const mutation = useMutation();
  const open = usePrivateDialogOpen();
  return <Dialog open={open} keepMounted fullWidth maxWidth="sm" onClose={() => { if (!mutation.pending) close(); }} aria-labelledby="confirmation-title" aria-describedby="confirmation-description">
    <DialogTitle id="confirmation-title">{title}</DialogTitle>
    <DialogContent>
      <DialogContentText id="confirmation-description">{children}</DialogContentText>
      {mutation.error && <Failure error={mutation.error} />}
    </DialogContent>
    <DialogActions sx={{ flexWrap: 'wrap', gap: 1 }}>
      <Button onClick={close} disabled={mutation.pending} autoFocus>Cancel</Button>
      <Button color="secondary" variant="contained" startIcon={icon} disabled={mutation.pending} onClick={() => { void mutation.run(write, done); }}>{mutation.pending ? 'Saving...' : label}</Button>
    </DialogActions>
  </Dialog>;
}