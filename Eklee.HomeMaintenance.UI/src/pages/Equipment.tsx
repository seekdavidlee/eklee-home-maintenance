import { useState } from 'react';
import { Button, Link, Stack, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, Typography } from '@mui/material';
import Add from '@mui/icons-material/Add';
import { Link as RouterLink, useLocation, useNavigate, useParams } from 'react-router-dom';
import { EquipmentForm } from '../components/EquipmentForm';
import { Pagination } from '../components/Pagination';
import { Empty, Failure, Loading, NotFound } from '../components/States';
import { equipmentReturn } from '../services/equipmentNavigation';
import { useRuntime } from '../services/Runtime';
import { useResource } from '../services/useResource';
import { positiveId } from '../services/validation';
import type { Equipment } from '../types';

export function EquipmentList() {
  const { api, revision } = useRuntime();
  const [query, setQuery] = useState({ page: 1, pageSize: 20 });
  const result = useResource(`equipment:${query.page}:${query.pageSize}:${revision}`, signal => api.listEquipmentPage(query, signal));
  return <Stack spacing={2.5}>
    <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 1 }}>
      <Typography variant="h1">Equipment</Typography>
      <Button component={RouterLink} to="/equipment/new" variant="contained" startIcon={<Add />}>Add equipment</Button>
    </Stack>
    {result.loading && <Loading label="Loading equipment" />}
    {result.error && <Failure error={result.error} retry={result.retry} />}
    {result.data && (result.data.items.length === 0 ? <Empty title="No equipment found" /> : <>
      <TableContainer sx={{ bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 1 }}>
        <Table aria-label="Equipment" sx={{ minWidth: 500, tableLayout: 'fixed', overflowWrap: 'anywhere' }}>
          <TableHead><TableRow><TableCell>Name</TableCell><TableCell>Manufacturer</TableCell><TableCell>Serial number</TableCell><TableCell>Warranty date</TableCell></TableRow></TableHead>
          <TableBody>{result.data.items.map(item => <TableRow key={item.id} hover>
            <TableCell><Link component={RouterLink} to={`/equipment/${item.id}`}>{item.name}</Link></TableCell>
            <TableCell>{item.manufacturerName || '-'}</TableCell><TableCell>{item.serialNumber || '-'}</TableCell>
            <TableCell>{item.warrantyDate ? <time dateTime={item.warrantyDate}>{item.warrantyDate}</time> : '-'}</TableCell>
          </TableRow>)}</TableBody>
        </Table>
      </TableContainer>
      <Pagination data={result.data} change={(page, pageSize) => setQuery({ page, pageSize })} />
    </>)}
  </Stack>;
}

export function NewEquipment() {
  const { api, changed } = useRuntime();
  const navigate = useNavigate();
  const origin = equipmentReturn(useLocation().state);
  const finish = (equipment?: Equipment) => {
    if (equipment) changed();
    void navigate(origin?.path ?? '/equipment', { replace: true,
      state: origin ? { equipmentReturn: { ...origin, equipment: equipment ?? origin.equipment } } : null });
  };
  return <Stack spacing={2.5}><Typography variant="h1">Add equipment</Typography>
    <EquipmentForm write={api.createEquipment} saved={finish} cancel={() => finish()} />
  </Stack>;
}

export function EditEquipment() {
  const id = positiveId(useParams().id);
  return id === null ? <NotFound /> : <EquipmentEditor key={id} id={id} />;
}

function EquipmentEditor({ id }: { id: number }) {
  const { api, changed } = useRuntime();
  const navigate = useNavigate();
  const result = useResource(`equipment:${id}`, signal => api.getEquipment(id, signal));
  return <Stack spacing={2.5}><Typography variant="h1">Edit equipment</Typography>
    {result.loading && <Loading label="Loading equipment" />}
    {result.error && <Failure error={result.error} retry={result.retry} />}
    {result.data && <EquipmentForm equipment={result.data} write={body => api.updateEquipment(id, body)}
      saved={() => { changed(); void navigate('/equipment', { replace: true }); }} cancel={() => { void navigate('/equipment'); }} />}
  </Stack>;
}