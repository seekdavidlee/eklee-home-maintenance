import { useState } from 'react';
import { Box, Button, Stack, TextField } from '@mui/material';
import SaveOutlined from '@mui/icons-material/SaveOutlined';
import type { Equipment, EquipmentRequest } from '../types';
import { equipmentFields } from '../types';
import { ApiError } from '../services/errors';
import { useMutation } from '../services/useMutation';
import { calendarDate } from '../services/validation';
import { Failure } from './States';

export function EquipmentForm({ equipment, write, saved, cancel }: {
  equipment?: Equipment;
  write: (body: EquipmentRequest) => Promise<Equipment>;
  saved: (equipment: Equipment) => void;
  cancel: () => void;
}) {
  const [draft, setDraft] = useState<EquipmentRequest>(() => ({
    name: equipment?.name ?? '', serialNumber: equipment?.serialNumber ?? null,
    manufacturerName: equipment?.manufacturerName ?? null, purchaseDate: equipment?.purchaseDate ?? null,
    warrantyDate: equipment?.warrantyDate ?? null, warrantyDetails: equipment?.warrantyDetails ?? null,
    notes: equipment?.notes ?? null,
  }));
  const [errors, setErrors] = useState<Record<string, string>>({});
  const mutation = useMutation();
  const fields = { ...(mutation.error instanceof ApiError ? mutation.error.fields : {}), ...errors };
  const submit = () => {
    const body = { ...draft, name: draft.name.trim() };
    const validation: Record<string, string> = {};
    if (!body.name) validation.name = 'A nonblank equipment name is required.';
    for (const field of equipmentFields) {
      const value = body[field.key];
      if (!value) continue;
      if ('type' in field && !calendarDate(value)) validation[field.key.toLowerCase()] = 'Enter a valid calendar date.';
      if ('maxLength' in field && value.length > field.maxLength) validation[field.key.toLowerCase()] = `Use at most ${field.maxLength} characters.`;
    }
    setErrors(validation);
    if (!Object.keys(validation).length) void mutation.run(() => write(body), saved);
  };
  return <Box component="form" aria-label={equipment ? 'Edit equipment' : 'Add equipment'} noValidate sx={{ maxWidth: 760 }}
    onSubmit={event => { event.preventDefault(); submit(); }}>
    <Stack spacing={2}>
      {mutation.error && <Failure error={mutation.error} />}
      {equipmentFields.map(field => {
        const value = draft[field.key] ?? '';
        const error = fields[field.key.toLowerCase()];
        return <TextField key={field.key} label={field.label} value={value}
          required={field.key === 'name'} autoFocus={field.key === 'name'} disabled={mutation.pending}
          type={'type' in field ? field.type : 'text'} multiline={'multiline' in field} minRows={'multiline' in field ? 2 : undefined}
          onChange={event => {
            const next = event.target.value;
            setDraft(current => field.key === 'name' ? { ...current, name: next } : { ...current, [field.key]: next || null });
            setErrors({});
          }}
          error={Boolean(error)} helperText={error || (field.key === 'notes' || field.key === 'warrantyDetails' ? `${value.length}/${field.maxLength}` : undefined)}
          slotProps={{ inputLabel: { shrink: 'type' in field ? true : undefined }, htmlInput: { maxLength: 'maxLength' in field ? field.maxLength : undefined } }} />;
      })}
      <Stack direction="row" spacing={1} sx={{ justifyContent: 'flex-end' }}>
        <Button type="button" disabled={mutation.pending} onClick={cancel}>Cancel</Button>
        <Button type="submit" variant="contained" disabled={mutation.pending} startIcon={<SaveOutlined />}>
          {mutation.pending ? 'Saving equipment...' : 'Save equipment'}
        </Button>
      </Stack>
    </Stack>
  </Box>;
}