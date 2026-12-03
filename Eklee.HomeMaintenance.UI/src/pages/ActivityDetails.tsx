import { useState } from 'react';
import { Button, Chip, Dialog, DialogContent, DialogTitle, Stack, Typography } from '@mui/material';
import ArchiveOutlined from '@mui/icons-material/ArchiveOutlined';
import CheckOutlined from '@mui/icons-material/CheckOutlined';
import { useLocation, useNavigate, useParams } from 'react-router-dom';
import { useRuntime } from '../services/Runtime';
import { useResource } from '../services/useResource';
import { positiveId } from '../services/validation';
import { equipmentReturn } from '../services/equipmentNavigation';
import { ActivityForm } from '../components/ActivityForm';
import { Confirmation } from '../components/Confirmation';
import { EntryForm } from '../components/EntryForm';
import { BackLink, Failure, Loading, NotFound } from '../components/States';

export function ActivityDetails() {
  const { id } = useParams();
  const parsed = positiveId(id);
  return parsed ? <Details key={parsed} id={parsed} /> : <NotFound />;
}

function Details({ id }: { id: number }) {
  const { api, changed, revision } = useRuntime();
  const navigate = useNavigate();
  const location = useLocation();
  const [archiving, setArchiving] = useState(false);
  const [logging, setLogging] = useState(false);
  const resource = useResource(`activity:${id}:${revision}`, signal => api.getActivity(id, signal), true);
  return <Stack spacing={2.5}>
    <BackLink to="/">Back to activities</BackLink>
    {resource.loading && <Loading label="Loading activity" />}
    {resource.error && <Failure error={resource.error} retry={resource.retry} />}
    {resource.data && <>
      <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 1 }}>
        <Typography variant="h1" sx={{ overflowWrap: 'anywhere', minWidth: 0 }}>{resource.data.name}</Typography>
        <Chip size="small" variant="outlined" label={resource.data.isArchived ? 'Archived' : 'Active'} color={resource.data.isArchived ? 'default' : 'primary'} />
      </Stack>
      {!resource.data.isArchived && <>
        <Stack direction="row" sx={{ alignItems: 'center', flexWrap: 'wrap', gap: 2 }}>
          <Typography>Next due: {resource.data.nextDueDate ? <time dateTime={resource.data.nextDueDate}>{resource.data.nextDueDate}</time> : 'Not scheduled'}</Typography>
          <Button variant="contained" startIcon={<CheckOutlined />} onClick={() => setLogging(true)}>Log completion</Button>
        </Stack>
        {logging && <Dialog open fullWidth maxWidth="sm" aria-labelledby="log-completion-title">
          <DialogTitle id="log-completion-title">Log completion</DialogTitle>
          <DialogContent sx={{ '&&': { pt: 2 } }}>
            <EntryForm activities={[resource.data]} fixedActivityId={id} close={() => setLogging(false)} />
          </DialogContent>
        </Dialog>}
      </>}
      <ActivityForm activity={resource.data} saved={() => {
        if (equipmentReturn(location.state)) void navigate(location.pathname, { replace: true, state: null });
        resource.retry();
      }} cancel={() => navigate('/')} />
      {!resource.data.isArchived && <Button color="secondary" startIcon={<ArchiveOutlined />} onClick={() => setArchiving(true)} sx={{ alignSelf: 'flex-start' }}>Archive activity</Button>}
      {archiving && <Confirmation title="Archive activity" label="Archive activity" icon={<ArchiveOutlined />} close={() => setArchiving(false)} write={async () => { await api.archiveActivity(id); changed(true); }} done={() => setArchiving(false)}>
        Archive {resource.data.name}? This cannot be restored.
      </Confirmation>}
    </>}
  </Stack>;
}