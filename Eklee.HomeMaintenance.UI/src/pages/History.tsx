import { useEffect, useState } from 'react';
import { Box, Button, IconButton, Link, Stack, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, TextField, Tooltip, Typography } from '@mui/material';
import Add from '@mui/icons-material/Add';
import DeleteOutline from '@mui/icons-material/DeleteOutlined';
import EditOutlined from '@mui/icons-material/EditOutlined';
import FilterAltOutlined from '@mui/icons-material/FilterAltOutlined';
import Clear from '@mui/icons-material/Clear';
import HistoryOutlined from '@mui/icons-material/HistoryOutlined';
import { Link as RouterLink, useLocation, useSearchParams } from 'react-router-dom';
import type { EntryQuery, MaintenanceEntry } from '../types';
import { useRuntime } from '../services/Runtime';
import { useResource } from '../services/useResource';
import { correctedPage, filterError, positiveId } from '../services/validation';
import { ActivitySelect } from '../components/ActivitySelect';
import { Confirmation } from '../components/Confirmation';
import { Pagination } from '../components/Pagination';
import { Empty, Failure, Loading } from '../components/States';

export function History({ activityId, archived = false }: { activityId?: number; archived?: boolean }) {
  const { api, lookup, revision, changed } = useRuntime();
  const location = useLocation();
  const [params, setParams] = useSearchParams();
  const page = positiveId(params.get('page') || '1') || 1;
  const size = Number(params.get('pageSize') || 20);
  const pageSize = [20, 50, 100].includes(size) ? size : 20;
  const selectedId = activityId || positiveId(params.get('activityId') || undefined) || undefined;
  const fromDate = params.get('fromDate') || '';
  const toDate = params.get('toDate') || '';
  const query: EntryQuery = { page, pageSize, activityId: selectedId, fromDate: fromDate || undefined, toDate: toDate || undefined };
  const [draft, setDraft] = useState({ activityId: selectedId || null, from: fromDate, to: toDate });
  const [validation, setValidation] = useState<string | null>(filterError(fromDate, toDate));
  const [deleting, setDeleting] = useState<MaintenanceEntry | null>(null);
  useEffect(() => {
    setDraft({ activityId: selectedId || null, from: fromDate, to: toDate });
    setValidation(filterError(fromDate, toDate));
  }, [selectedId, fromDate, toDate]);
  const resource = useResource(`history:${JSON.stringify(query)}:${revision}`, async signal => {
    const invalid = filterError(fromDate, toDate);
    if (invalid) throw new Error(invalid);
    const [initial, catalog] = await Promise.all([api.listEntries(query, signal), activityId ? Promise.resolve([]) : lookup.all(signal)]);
    const corrected = correctedPage(page, pageSize, initial.totalCount);
    const result = corrected === page ? initial : await api.listEntries({ ...query, page: corrected }, signal);
    const references = await lookup.references(result.items.map(entry => entry.activityId), signal);
    return { result, catalog, references };
  });
  const responsePage = resource.data?.result.page;
  useEffect(() => {
    if (responsePage && responsePage !== page) {
      const updated = new URLSearchParams(params);
      updated.set('page', String(responsePage));
      setParams(updated, { replace: true });
    }
  }, [responsePage, page, params, setParams]);
  const returnTo = encodeURIComponent(`${location.pathname}${location.search}`);
  const newPath = `/maintenance-entries/new?returnTo=${returnTo}${activityId ? `&activityId=${activityId}` : ''}`;
  const recordAction = !archived ? <Button component={RouterLink} to={newPath} variant="contained" startIcon={<Add />}>{activityId ? 'Log completion' : 'Record maintenance'}</Button> : undefined;
  const title = activityId ? 'Activity log' : 'Maintenance history';
  const changePage = (nextPage: number, nextSize: number) => {
    const updated = new URLSearchParams(params);
    updated.set('page', String(nextPage));
    updated.set('pageSize', String(nextSize));
    setParams(updated);
  };
  const applyFilters = (clear = false) => {
    const next = clear ? { activityId: null, from: '', to: '' } : draft;
    const error = filterError(next.from, next.to);
    setValidation(error);
    if (error) return;
    if (clear) setDraft(next);
    const updated = new URLSearchParams();
    updated.set('pageSize', String(pageSize));
    if (!activityId && next.activityId) updated.set('activityId', String(next.activityId));
    if (next.from) updated.set('fromDate', next.from);
    if (next.to) updated.set('toDate', next.to);
    setParams(updated);
  };
  return <Stack component="section" spacing={2} aria-label={title}>
    <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 1 }}>
      <Typography component={activityId ? 'h2' : 'h1'} variant={activityId ? 'h2' : 'h1'} sx={{ display: 'flex', alignItems: 'center', gap: 1 }}><HistoryOutlined color="primary" />{title}</Typography>
      {recordAction}
    </Stack>
    <Box component="form" aria-label="Maintenance history filters" noValidate onSubmit={event => { event.preventDefault(); applyFilters(); }}>
      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'minmax(0, 1fr)', sm: activityId ? '1fr 1fr' : 'minmax(180px, 2fr) 1fr 1fr' }, gap: 2 }}>
        {!activityId && <ActivitySelect activities={resource.data?.catalog || []} value={draft.activityId} onChange={id => setDraft({ ...draft, activityId: id })} all disabled={resource.loading || Boolean(resource.error) || Boolean(deleting)} />}
        <TextField label="From" type="date" value={draft.from} onChange={event => { setDraft({ ...draft, from: event.target.value }); setValidation(null); }} error={Boolean(validation)} helperText={validation} disabled={Boolean(deleting)} slotProps={{ inputLabel: { shrink: true } }} />
        <TextField label="To" type="date" value={draft.to} onChange={event => { setDraft({ ...draft, to: event.target.value }); setValidation(null); }} error={Boolean(validation)} disabled={Boolean(deleting)} slotProps={{ inputLabel: { shrink: true } }} />
      </Box>
      <Stack direction="row" spacing={1} sx={{ justifyContent: 'flex-end', mt: 2, flexWrap: 'wrap', gap: 1 }}>
        <Button startIcon={<Clear />} onClick={() => applyFilters(true)} disabled={Boolean(deleting)}>Clear</Button>
        <Button type="submit" variant="outlined" startIcon={<FilterAltOutlined />} disabled={Boolean(deleting)}>Apply filters</Button>
      </Stack>
    </Box>
    {resource.loading && <Loading label="Loading maintenance history" />}
    {resource.error && <Failure error={resource.error} retry={resource.retry} />}
    {resource.data && <Box>
      {resource.data.result.items.length === 0 ? <Empty title="No maintenance recorded" action={recordAction} /> : <TableContainer sx={{ bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 1 }}>
        <Table aria-label="Maintenance entries" sx={{ minWidth: 680, tableLayout: 'fixed' }}>
          <TableHead><TableRow><TableCell width="18%">Date</TableCell><TableCell width="30%">Activity</TableCell><TableCell width="34%">Notes</TableCell><TableCell width="18%">Actions</TableCell></TableRow></TableHead>
          <TableBody>{resource.data.result.items.map(entry => {
            const activity = resource.data?.references.get(entry.activityId);
            const editPath = `/maintenance-entries/${entry.id}?returnTo=${returnTo}`;
            return <TableRow key={entry.id} hover>
              <TableCell><Link component={RouterLink} to={editPath}><time dateTime={entry.maintenanceDate}>{entry.maintenanceDate}</time></Link></TableCell>
              <TableCell><Link component={RouterLink} to={`/activities/${entry.activityId}`}>{activity?.name || `Activity #${entry.activityId}`}</Link>{activity?.isArchived && <Typography variant="body2" color="text.secondary">Archived</Typography>}</TableCell>
              <TableCell sx={{ whiteSpace: 'pre-wrap' }}>{entry.notes || ''}</TableCell>
              <TableCell>
                <Tooltip title={`Edit entry ${entry.id}`}><IconButton component={RouterLink} to={editPath} aria-label={`Edit entry ${entry.id}`}><EditOutlined fontSize="small" /></IconButton></Tooltip>
                <Tooltip title={`Delete entry ${entry.id}`}><IconButton color="secondary" aria-label={`Delete entry ${entry.id}`} onClick={() => setDeleting(entry)}><DeleteOutline fontSize="small" /></IconButton></Tooltip>
              </TableCell>
            </TableRow>;
          })}</TableBody>
        </Table>
      </TableContainer>}
      <Pagination data={resource.data.result} pending={Boolean(deleting)} change={changePage} />
    </Box>}
    {deleting && <Confirmation title="Delete maintenance entry?" label="Delete entry" icon={<DeleteOutline />} close={() => setDeleting(null)} write={async () => { await api.deleteEntry(deleting.id); changed(); }} done={() => setDeleting(null)}>
      Delete {resource.data?.references.get(deleting.activityId)?.name || `Activity #${deleting.activityId}`} on {deleting.maintenanceDate}? {deleting.notes} This cannot be undone.
    </Confirmation>}
  </Stack>;
}