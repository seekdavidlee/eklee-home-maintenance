import { useState } from 'react';
import { Box, Button, Card, CardActions, CardContent, IconButton, Link, Stack, Tooltip, Typography } from '@mui/material';
import CheckOutlined from '@mui/icons-material/CheckOutlined';
import EventOutlined from '@mui/icons-material/EventOutlined';
import HistoryOutlined from '@mui/icons-material/HistoryOutlined';
import TaskAltOutlined from '@mui/icons-material/TaskAltOutlined';
import { Link as RouterLink, Navigate } from 'react-router-dom';
import type { Activity } from '../types';
import { useRuntime } from '../services/Runtime';
import { loadAllActivities } from '../services/activityLookup';
import { useResource } from '../services/useResource';
import { CompletionDialog } from '../components/EntryForm';
import { Failure, Loading } from '../components/States';
import { MaintenanceHistoryDialog } from './Activities';

const dashboardDateFormatter = new Intl.DateTimeFormat('en-US', {
  weekday: 'long', month: 'short', day: 'numeric', year: 'numeric', timeZone: 'UTC',
});

function formatDashboardDate(date: string) {
  return dashboardDateFormatter.format(new Date(`${date}T00:00:00Z`));
}

export function Dashboard() {
  const { api, revision } = useRuntime();
  const [visibleCount, setVisibleCount] = useState(10);
  const [logging, setLogging] = useState<Activity | null>(null);
  const [viewing, setViewing] = useState<Activity | null>(null);
  const resource = useResource(`dashboard:${revision}`, async signal => {
    const activities = await loadAllActivities(api, signal, false);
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
  const today = new Date();
  const daysUntilDue = activity.nextDueDate === null ? null : Math.round(
    (Date.parse(`${activity.nextDueDate}T00:00:00Z`) - Date.UTC(today.getFullYear(), today.getMonth(), today.getDate())) / 86400000,
  );
  const dueDescription = daysUntilDue === null ? null : daysUntilDue === 0 ? '0 days, due today'
    : `${Math.abs(daysUntilDue)} ${Math.abs(daysUntilDue) === 1 ? 'day' : 'days'} ${daysUntilDue > 0 ? 'left' : 'overdue'}`;
  const latest = useResource(`dashboard-completion:${activity.id}:${revision}`, async signal => {
    const entries = await api.listEntries({ activityId: activity.id, page: 1, pageSize: 1 }, signal);
    return entries.items[0]?.maintenanceDate ?? null;
  });
  return <Card variant="outlined">
    <CardContent>
      <Stack spacing={1}>
        <Typography variant="h3" sx={{ overflowWrap: 'anywhere' }}><Link component={RouterLink} to={`/activities/${activity.id}`}>{activity.name}</Link></Typography>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
          <Tooltip title="Next due"><Box component="span" role="img" tabIndex={0} aria-label="Next due" sx={{ display: 'flex' }}><EventOutlined fontSize="small" /></Box></Tooltip>
          <Typography>{activity.nextDueDate ? <><time dateTime={activity.nextDueDate}>{formatDashboardDate(activity.nextDueDate)}</time> ({dueDescription})</> : 'Not scheduled'}</Typography>
        </Stack>
        {latest.data && <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
          <Tooltip title="Last completed"><Box component="span" role="img" tabIndex={0} aria-label="Last completed" sx={{ display: 'flex' }}><TaskAltOutlined fontSize="small" /></Box></Tooltip>
          <Typography><time dateTime={latest.data}>{formatDashboardDate(latest.data)}</time></Typography>
        </Stack>}
        {latest.error && <Failure error={latest.error} retry={latest.retry} />}
      </Stack>
    </CardContent>
    <CardActions>
      <Tooltip title={`Mark complete for ${activity.name}`}><IconButton aria-label={`Mark complete for ${activity.name}`} onClick={log}><CheckOutlined /></IconButton></Tooltip>
      <Tooltip title={`View maintenance history for ${activity.name}`}><IconButton aria-label={`View maintenance history for ${activity.name}`} onClick={view}><HistoryOutlined /></IconButton></Tooltip>
    </CardActions>
  </Card>;
}