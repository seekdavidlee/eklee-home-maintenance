import { TablePagination } from '@mui/material';
import type { PagedResult } from '../types';

export function Pagination<T>({ data, pending, change }: {
  data: PagedResult<T>;
  pending?: boolean;
  change: (page: number, size: number) => void;
}) {
  return <TablePagination
    component="div"
    count={data.totalCount}
    page={data.page - 1}
    rowsPerPage={data.pageSize}
    rowsPerPageOptions={[20, 50, 100]}
    onPageChange={(_event, page) => change(page + 1, data.pageSize)}
    onRowsPerPageChange={event => change(1, Number(event.target.value))}
    disabled={pending}
    showFirstButton
    showLastButton
    sx={{ '.MuiTablePagination-toolbar': { flexWrap: 'wrap', justifyContent: 'flex-end', px: 0 }, '.MuiTablePagination-spacer': { display: 'none' } }}
  />;
}