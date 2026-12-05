import { useState } from 'react';
import { Box, Button, Card, CardActions, CardContent, IconButton, Link, Stack, Tooltip, Typography } from '@mui/material';
import CheckOutlined from '@mui/icons-material/CheckOutlined';
import HistoryOutlined from '@mui/icons-material/HistoryOutlined';
import { Link as RouterLink, Navigate } from 'react-router-dom';
import type { Activity } from '../types';
import { useRuntime } from '../services/Runtime';
import { loadAllActivities } from '../services/activityLookup';
import { useResource } from '../services/useResource';
import { CompletionDialog } from '../components/EntryForm';
import { Failure, Loading } from '../components/States';
import { MaintenanceHistoryDialog } from './Activities';

export function Dashboard() {
  const { api, revision } = useRuntime();
  const [visibleCount, setVisibleCount] = useState(10);
  const [logging, setLogging] = useState<Activity | null>(null);
  const [viewing, setViewing] = useState<Activity | null>(null);
  const resource = useResource(`dashboard:${revision}`, async signal => {
    const activities = await loadAllActivities(api, signal);
    return activities.filter(activity => !activity.isArchived).sort((first, second) => {
      if (first.nextDueDate === null && second.nextDueDate !== null) return 1;
      if (first.nextDueDate !== null && second.nextDueDate === null) return -1;
      return (first.nextDueDate ?? '').localeCompare(second.nextDueDate ?? '') || first.id - second.id;
    });
  });
  const visible = resource.data?.slice(0, visibleCount) ?? [];
  if (resource.data?.length === 0) return <Navigate to="/activities" replace />;
  return <Stack spacing={2.5}>
    <Typography variant="h1">Upcoming maintenance</Typography>
    {resource.loading && <Loading label="Loading upcoming maintenance" />}
    {resource.error && <Failure error={resource.error} retry={resource.retry} />}
    {resource.data && <>
      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(2, minmax(0, 1fr))', md: 'repeat(3, minmax(0, 1fr))' }, gap: 2 }}>
        {visible.map(activity => <DashboardTile key={activity.id} activity={activity} log={() => setLogging(activity)} view={() => setViewing(activity)} />)}
      </Box>
      {visibleCount < resource.data.length && <Button onClick={() => setVisibleCount(count => count + 5)} sx={{ alignSelf: 'flex-start' }}>Show more</Button>}
    </>}
    {viewing && <MaintenanceHistoryDialog activity={viewing} close={() => setViewing(null)} />}
    {logging && <CompletionDialog activity={logging} close={() => setLogging(null)} />}
  </Stack>;
}

function DashboardTile({ activity, log, view }: { activity: Activity; log: () => void; view: () => void }) {
  const { api, revision } = useRuntime();
  const latest = useResource(`dashboard-completion:${activity.id}:${revision}`, async signal => {
    const entries = await api.listEntries({ activityId: activity.id, page: 1, pageSize: 1 }, signal);
    return entries.items[0]?.maintenanceDate ?? null;
  });
  return <Card variant="outlined">
    <CardContent>
      <Stack spacing={1}>
        <Typography variant="h3" sx={{ overflowWrap: 'anywhere' }}><Link component={RouterLink} to={`/activities/${activity.id}`}>{activity.name}</Link></Typography>
        <Typography>Next due: {activity.nextDueDate ? <time dateTime={activity.nextDueDate}>{activity.nextDueDate}</time> : 'Not scheduled'}</Typography>
        {latest.data && <Typography>Last completed: <time dateTime={latest.data}>{latest.data}</time></Typography>}
        {latest.error && <Failure error={latest.error} retry={latest.retry} />}
      </Stack>
    </CardContent>
    <CardActions>
      <Tooltip title={`Mark complete for ${activity.name}`}><IconButton aria-label={`Mark complete for ${activity.name}`} onClick={log}><CheckOutlined /></IconButton></Tooltip>
      <Tooltip title={`View maintenance history for ${activity.name}`}><IconButton aria-label={`View maintenance history for ${activity.name}`} onClick={view}><HistoryOutlined /></IconButton></Tooltip>
    </CardActions>
  </Card>;
}