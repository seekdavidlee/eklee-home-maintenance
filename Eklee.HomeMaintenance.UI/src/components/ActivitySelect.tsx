import { Autocomplete, TextField } from '@mui/material';
import type { Activity } from '../types';

export function ActivitySelect({ activities, value, onChange, label = 'Activity', all = false, error, disabled }: {
  activities: Activity[];
  value: number | null;
  onChange: (id: number | null) => void;
  label?: string;
  all?: boolean;
  error?: string;
  disabled?: boolean;
}) {
  return <Autocomplete
    options={activities}
    value={activities.find(activity => activity.id === value) || null}
    getOptionLabel={activity => `${activity.name}${activity.isArchived ? ' (archived)' : ''} (#${activity.id})`}
    isOptionEqualToValue={(option, selected) => option.id === selected.id}
    onChange={(_event, activity) => onChange(activity?.id || null)}
    disabled={disabled}
    renderInput={params => <TextField {...params} label={label} placeholder={all ? 'All activities' : 'Select activity'} required={!all} error={Boolean(error)} helperText={error} />}
    sx={{ minWidth: 0, width: '100%' }}
  />;
}