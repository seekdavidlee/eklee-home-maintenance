import { useEffect, useRef, useState } from 'react';
import { Box, Button, Chip, Dialog, DialogActions, DialogContent, DialogTitle, FormControlLabel, IconButton, Link, Stack, Switch, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, Tooltip, Typography } from '@mui/material';
import Add from '@mui/icons-material/Add';
import ArchiveOutlined from '@mui/icons-material/ArchiveOutlined';
import CheckOutlined from '@mui/icons-material/CheckOutlined';
import EditOutlined from '@mui/icons-material/EditOutlined';
import HomeOutlined from '@mui/icons-material/HomeOutlined';
import HistoryOutlined from '@mui/icons-material/HistoryOutlined';
import Close from '@mui/icons-material/Close';
import { Link as RouterLink, useLocation, useNavigate } from 'react-router-dom';
import type { Activity } from '../types';
import { useRuntime } from '../services/Runtime';
import { useResource } from '../services/useResource';
import { correctedPage, localToday } from '../services/validation';
import { equipmentReturn } from '../services/equipmentNavigation';
import { ActivityDialog } from '../components/ActivityForm';
import { Confirmation } from '../components/Confirmation';
import { EntryForm } from '../components/EntryForm';
import { Pagination } from '../components/Pagination';
import { Empty, Failure, Loading } from '../components/States';

function MaintenanceHistoryDialog({ activity, close }: { activity: Activity; close: () => void }) {
  const { api, revision } = useRuntime();
  const [query, setQuery] = useState({ activityId: activity.id, page: 1, pageSize: 20 });
  const resource = useResource(`activity-history:${JSON.stringify(query)}:${revision}`, async signal => {
    const result = await api.listEntries(query, signal);
    const page = correctedPage(query.page, query.pageSize, result.totalCount);
    return page === query.page ? result : api.listEntries({ ...query, page }, signal);
  });
  return <Dialog open fullWidth maxWidth="md" onClose={close} aria-labelledby="maintenance-history-title">
    <DialogTitle id="maintenance-history-title" sx={{ overflowWrap: 'anywhere' }}>Maintenance history for {activity.name}</DialogTitle>
    <DialogContent>
      {resource.loading && <Loading label="Loading maintenance history" />}
      {resource.error && <Failure error={resource.error} retry={resource.retry} />}
      {resource.data && <>
        {resource.data.items.length === 0 ? <Empty title="No maintenance recorded" /> : <TableContainer>
          <Table aria-label="Maintenance history" sx={{ tableLayout: 'fixed' }}>
            <TableHead><TableRow><TableCell sx={{ width: { xs: '40%', sm: '25%' } }}>Date</TableCell><TableCell>Notes</TableCell></TableRow></TableHead>
            <TableBody>{resource.data.items.map(entry => <TableRow key={entry.id}>
              <TableCell><time dateTime={entry.maintenanceDate}>{entry.maintenanceDate}</time></TableCell>
              <TableCell sx={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{entry.notes || '-'}</TableCell>
            </TableRow>)}</TableBody>
          </Table>
        </TableContainer>}
        <Pagination data={resource.data} change={(page, pageSize) => setQuery({ ...query, page, pageSize })} />
      </>}
    </DialogContent>
    <DialogActions><Button startIcon={<Close />} onClick={close}>Close</Button></DialogActions>
  </Dialog>;
}

export function Activities() {
  const { api, revision, changed } = useRuntime();
  const location = useLocation();
  const navigate = useNavigate();
  const restored = equipmentReturn(location.state);
  const [query, setQuery] = useState(() => restored?.query ?? { page: 1, pageSize: 20, includeArchived: false });
  const [editing, setEditing] = useState<Activity | 'new' | null>(() => restored ? restored.activity ?? 'new' : null);
  const [archiving, setArchiving] = useState<Activity | null>(null);
  const [logging, setLogging] = useState<Activity | null>(null);
  const [viewing, setViewing] = useState<Activity | null>(null);
  const initialLoadHandled = useRef(Boolean(restored));
  const closeEditor = () => {
    setEditing(null);
    if (restored) void navigate('/', { replace: true, state: null });
  };
  const resource = useResource(`activities:${JSON.stringify(query)}:${revision}`, async signal => {
    const result = await api.listActivities(query, signal);
    const page = correctedPage(query.page, query.pageSize, result.totalCount);
    return page === query.page ? result : api.listActivities({ ...query, page }, signal);
  });
  const activityIds = resource.data?.items.map(activity => activity.id) ?? [];
  const history = useResource(`activity-history-availability:${JSON.stringify(activityIds)}:${revision}`, async signal => {
    const results = await Promise.all(activityIds.map(async activityId => {
      const entries = await api.listEntries({ activityId, page: 1, pageSize: 1 }, signal);
      return entries.totalCount > 0 ? activityId : null;
    }));
    return new Set(results.filter(activityId => activityId !== null));
  });
  const responsePage = resource.data?.page;
  useEffect(() => {
    if (responsePage && responsePage !== query.page) setQuery(current => ({ ...current, page: responsePage }));
  }, [responsePage, query.page]);
  useEffect(() => {
    if (resource.data && !initialLoadHandled.current) {
      initialLoadHandled.current = true;
      if (resource.data.totalCount === 0) setEditing(current => current ?? 'new');
    }
  }, [resource.data]);
  const create = <Button variant="contained" startIcon={<Add />} onClick={() => setEditing('new')}>Create activity</Button>;
  const today = localToday();
  return <Stack spacing={2.5}>
    <Typography variant="h1" sx={{ display: 'flex', alignItems: 'center', gap: 1 }}><HomeOutlined color="primary" />Activities</Typography>
    <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 1 }}>
      <FormControlLabel control={<Switch checked={query.includeArchived} onChange={(_event, checked) => setQuery({ ...query, page: 1, includeArchived: checked })} />} label="Include archived" />
      {create}
    </Stack>
    {resource.loading && <Loading label="Loading activities" />}
    {resource.error && <Failure error={resource.error} retry={resource.retry} />}
    {history.error && <Failure error={history.error} retry={history.retry} />}
    {resource.data && <Box>
      {resource.data.items.length === 0 ? <Empty title="No activities found" /> : <TableContainer sx={{ bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 1 }}>
        <Table aria-label="Activities" sx={{ minWidth: 760, tableLayout: 'fixed' }}>
          <TableHead><TableRow><TableCell width="18%">Activity</TableCell><TableCell width="21%">Description</TableCell><TableCell width="15%">Equipment</TableCell><TableCell width="14%">Next due</TableCell><TableCell width="12%">Status</TableCell><TableCell width="20%">Actions</TableCell></TableRow></TableHead>
          <TableBody>{resource.data.items.map(activity => <TableRow key={activity.id} hover>
            <TableCell><Link component={RouterLink} to={`/activities/${activity.id}`}>{activity.name}</Link></TableCell>
            <TableCell>{activity.description || ''}</TableCell>
            <TableCell sx={{ overflowWrap: 'anywhere' }}>{activity.equipmentName || '-'}</TableCell>
            <TableCell>{!activity.isArchived && activity.nextDueDate ? <>
              <time dateTime={activity.nextDueDate}>{activity.nextDueDate}</time>
              {activity.nextDueDate < today && <Typography variant="body2" color="error">Overdue</Typography>}
            </> : '-'}</TableCell>
            <TableCell><Chip size="small" variant="outlined" label={activity.isArchived ? 'Archived' : 'Active'} color={activity.isArchived ? 'default' : 'primary'} /></TableCell>
            <TableCell>
              {history.data?.has(activity.id) && <Tooltip title={`View maintenance history for ${activity.name}`}><IconButton aria-label={`View maintenance history for ${activity.name}`} onClick={() => setViewing(activity)}><HistoryOutlined fontSize="small" /></IconButton></Tooltip>}
              {!activity.isArchived && <Tooltip title={`Log completion for ${activity.name}`}><IconButton aria-label={`Log completion for ${activity.name}`} onClick={() => setLogging(activity)}><CheckOutlined fontSize="small" /></IconButton></Tooltip>}
              <Tooltip title={`Edit ${activity.name}`}><IconButton aria-label={`Edit ${activity.name}`} onClick={() => setEditing(activity)}><EditOutlined fontSize="small" /></IconButton></Tooltip>
              {!activity.isArchived && <Tooltip title={`Archive ${activity.name}`}><IconButton color="secondary" aria-label={`Archive ${activity.name}`} onClick={() => setArchiving(activity)}><ArchiveOutlined fontSize="small" /></IconButton></Tooltip>}
            </TableCell>
          </TableRow>)}</TableBody>
        </Table>
      </TableContainer>}
      <Pagination data={resource.data} change={(page, pageSize) => setQuery({ ...query, page, pageSize })} />
    </Box>}
    {editing && <ActivityDialog activity={editing === 'new' ? undefined : editing} query={query} close={closeEditor} saved={closeEditor} />}
    {viewing && <MaintenanceHistoryDialog activity={viewing} close={() => setViewing(null)} />}
    {logging && <Dialog open fullWidth maxWidth="sm" aria-labelledby="log-completion-title">
      <DialogTitle id="log-completion-title">Log completion</DialogTitle>
      <DialogContent sx={{ '&&': { pt: 2 } }}><EntryForm activities={[logging]} fixedActivityId={logging.id} close={() => setLogging(null)} /></DialogContent>
    </Dialog>}
    {archiving && <Confirmation title="Archive activity" label="Archive activity" icon={<ArchiveOutlined />} close={() => setArchiving(null)} write={async () => { await api.archiveActivity(archiving.id); changed(true); }} done={() => setArchiving(null)}>
      Archive {archiving.name}? This cannot be restored.
    </Confirmation>}
  </Stack>;
}