import { Button, Stack, Typography } from '@mui/material';
import Add from '@mui/icons-material/Add';
import { Link as RouterLink, useParams, useSearchParams } from 'react-router-dom';
import { useRuntime } from '../services/Runtime';
import { useResource } from '../services/useResource';
import { positiveId, safeReturn } from '../services/validation';
import { EntryForm } from '../components/EntryForm';
import { BackLink, Failure, Loading, NotFound } from '../components/States';

export function EntryEditor({ create = false }: { create?: boolean }) {
  const { id } = useParams();
  const parsed = positiveId(id);
  return create || parsed ? <Editor key={create ? 'new' : parsed} id={create ? undefined : parsed!} /> : <NotFound />;
}

function Editor({ id }: { id?: number }) {
  const { api, lookup } = useRuntime();
  const [params] = useSearchParams();
  const back = safeReturn(params.get('returnTo'));
  const requestedActivity = !id ? positiveId(params.get('activityId') || undefined) || undefined : undefined;
  const resource = useResource(`entry:${id || 'new'}:${requestedActivity ?? ''}`, async signal => {
    if (requestedActivity) return { entry: undefined, activities: [await api.getActivity(requestedActivity, signal)] };
    const [entry, catalog] = await Promise.all([id ? api.getEntry(id, signal) : Promise.resolve(undefined), lookup.all(signal)]);
    const activities = [...catalog];
    if (entry && !activities.some(activity => activity.id === entry.activityId)) activities.push(await lookup.get(entry.activityId, signal));
    return { entry, activities };
  });
  return <Stack spacing={2.5}>
    <BackLink to={back}>Back to maintenance history</BackLink>
    <Typography variant="h1">{id ? `Edit maintenance entry #${id}` : requestedActivity ? 'Log completion' : 'Record maintenance'}</Typography>
    {resource.loading && <Loading label="Loading maintenance editor" />}
    {resource.error && <Failure error={resource.error} retry={resource.retry} />}
    {resource.data && <>
      {!resource.data.entry && !resource.data.activities.some(activity => !activity.isArchived) && <Button component={RouterLink} to="/" startIcon={<Add />} sx={{ alignSelf: 'flex-start' }}>Create activity</Button>}
      <EntryForm entry={resource.data.entry} activities={resource.data.activities} back={back} fixedActivityId={requestedActivity} />
    </>}
  </Stack>;
}