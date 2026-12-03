import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { EntryForm } from './EntryForm';
import { RuntimeContext } from '../services/Runtime';
import type { Runtime } from '../services/Runtime';
import { ApiError } from '../services/errors';

const activities = [
  { id: 1, name: 'Current archived', description: null, isArchived: true, schedule: null, nextDueDate: null },
  { id: 2, name: 'Other archived', description: null, isArchived: true, schedule: null, nextDueDate: null },
  { id: 101, name: 'Active beyond page one', description: null, isArchived: false, schedule: null, nextDueDate: null },
];
const entry = { id: 12, activityId: 1, maintenanceDate: '2026-11-08', notes: 'Retained notes' };

describe('shared entry editor', () => {
  it('allows retaining the current archived activity, not another archived activity', async () => {
    const updateEntry = vi.fn().mockRejectedValue(new ApiError(503, 'Service temporarily unavailable.'));
    const value = { api: { updateEntry }, changed: vi.fn() } as unknown as Runtime;
    render(<MemoryRouter><RuntimeContext.Provider value={value}><EntryForm entry={entry} activities={activities} back="/maintenance-entries" /></RuntimeContext.Provider></MemoryRouter>);
    await userEvent.click(screen.getByRole('combobox', { name: 'Activity' }));
    expect(screen.getByRole('option', { name: 'Current archived (archived) (#1)' })).toBeInTheDocument();
    expect(screen.queryByRole('option', { name: /Other archived/ })).not.toBeInTheDocument();
    expect(screen.getByRole('option', { name: /Active beyond page one/ })).toBeInTheDocument();
    await userEvent.keyboard('{Escape}');
    await userEvent.click(screen.getByRole('button', { name: 'Save entry' }));
    expect(await screen.findByText('Service temporarily unavailable.')).toBeInTheDocument();
    expect(updateEntry).toHaveBeenCalledWith(12, { activityId: 1, maintenanceDate: '2026-11-08', notes: 'Retained notes' });
    expect(screen.getByRole('textbox', { name: 'Notes (optional)' })).toHaveValue('Retained notes');
  });
  it('new entry starts without a fabricated activity and validates before save', async () => {
    const createEntry = vi.fn();
    const value = { api: { createEntry }, changed: vi.fn() } as unknown as Runtime;
    render(<MemoryRouter><RuntimeContext.Provider value={value}><EntryForm activities={activities} back="/maintenance-entries" /></RuntimeContext.Provider></MemoryRouter>);
    expect(screen.getByRole('combobox', { name: 'Activity' })).toHaveValue('');
    await userEvent.click(screen.getByRole('button', { name: 'Save entry' }));
    expect(screen.getByText('Choose an active activity.')).toBeInTheDocument();
    expect(createEntry).not.toHaveBeenCalled();
  });
});