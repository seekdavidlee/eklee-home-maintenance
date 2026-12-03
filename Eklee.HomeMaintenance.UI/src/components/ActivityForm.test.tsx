import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { ActivityDialog, ActivityForm } from './ActivityForm';
import { RuntimeContext } from '../services/Runtime';
import type { Runtime } from '../services/Runtime';
import { ApiError } from '../services/errors';
import { TestProviders, testApi } from '../test/helpers';

function runtime(createActivity = vi.fn().mockResolvedValue({ id: 1, name: 'Inspection', description: null, isArchived: false })) {
  return { api: { createActivity }, changed: vi.fn() } as unknown as Runtime;
}

describe('shared activity form', () => {
  it('defaults the first due date to today and submits it', () => {
    vi.useFakeTimers();
    try {
      vi.setSystemTime(new Date(2027, 2, 1, 0, 30));
      const value = runtime();
      render(<RuntimeContext.Provider value={value}><ActivityForm saved={vi.fn()} cancel={vi.fn()} /></RuntimeContext.Provider>);
      expect(screen.getByLabelText(/^First due date/)).toHaveValue('2027-03-01');
      fireEvent.change(screen.getByRole('textbox', { name: 'Name' }), { target: { value: 'Inspection' } });
      fireEvent.submit(screen.getByRole('form', { name: 'Create activity' }));
      expect(value.api.createActivity).toHaveBeenCalledWith({ name: 'Inspection', description: null,
        schedule: { interval: 1, unit: 'months', firstDueDate: '2027-03-01' } });
    } finally {
      vi.useRealTimers();
    }
  });
  it('validates nonblank names before requesting', async () => {
    const value = runtime();
    render(<RuntimeContext.Provider value={value}><ActivityForm saved={vi.fn()} cancel={vi.fn()} /></RuntimeContext.Provider>);
    await userEvent.click(screen.getByRole('button', { name: 'Create activity' }));
    expect(screen.getByText('A nonblank name is required.')).toBeInTheDocument();
    expect(value.api.createActivity).not.toHaveBeenCalled();
  });
  it('retains fields and safe server validation after failed save', async () => {
    const value = runtime(vi.fn().mockRejectedValue(new ApiError(422, 'Check fields.', { name: 'Name rejected.' })));
    render(<RuntimeContext.Provider value={value}><ActivityForm saved={vi.fn()} cancel={vi.fn()} /></RuntimeContext.Provider>);
    await userEvent.type(screen.getByRole('textbox', { name: 'Name' }), 'Inspection');
    fireEvent.change(screen.getByLabelText(/^First due date/), { target: { value: '2027-03-01' } });
    await userEvent.click(screen.getByRole('button', { name: 'Create activity' }));
    expect(await screen.findByText('Name rejected.')).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: 'Name' })).toHaveValue('Inspection');
  });
  it('disables duplicate writes and trims the submitted name', async () => {
    const createActivity = vi.fn().mockReturnValue(new Promise(() => {}));
    const value = runtime(createActivity);
    render(<RuntimeContext.Provider value={value}><ActivityForm saved={vi.fn()} cancel={vi.fn()} /></RuntimeContext.Provider>);
    await userEvent.type(screen.getByRole('textbox', { name: 'Name' }), ' Inspection ');
    fireEvent.change(screen.getByLabelText(/^First due date/), { target: { value: '2027-03-01' } });
    await userEvent.dblClick(screen.getByRole('button', { name: 'Create activity' }));
    expect(createActivity).toHaveBeenCalledTimes(1);
    expect(createActivity).toHaveBeenCalledWith({ name: 'Inspection', description: null, schedule: { interval: 1, unit: 'months', firstDueDate: '2027-03-01' } });
    expect(screen.getByRole('button', { name: 'Saving activity...' })).toBeDisabled();
  });
  it('requires a first due date and submits a recurring schedule', async () => {
    const value = runtime();
    render(<RuntimeContext.Provider value={value}><ActivityForm saved={vi.fn()} cancel={vi.fn()} /></RuntimeContext.Provider>);
    await userEvent.type(screen.getByRole('textbox', { name: 'Name' }), 'Inspection');
    expect(screen.queryByRole('checkbox', { name: 'Repeats' })).not.toBeInTheDocument();
    expect(screen.getByRole('spinbutton', { name: 'Repeat every' })).toBeVisible();
    fireEvent.change(screen.getByLabelText(/^First due date/), { target: { value: '' } });
    await userEvent.click(screen.getByRole('button', { name: 'Create activity' }));
    expect(screen.getByText('Enter a valid calendar date.')).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/^First due date/), { target: { value: '2027-03-01' } });
    fireEvent.change(screen.getByRole('spinbutton', { name: 'Repeat every' }), { target: { value: '3' } });
    await userEvent.click(screen.getByRole('button', { name: 'Create activity' }));
    expect(value.api.createActivity).toHaveBeenCalledWith({ name: 'Inspection', description: null,
      schedule: { interval: 3, unit: 'months', firstDueDate: '2027-03-01' } });
  });
  it('retains and updates an existing schedule', async () => {
    const updateActivity = vi.fn().mockResolvedValue({});
    const value = { api: { updateActivity }, changed: vi.fn() } as unknown as Runtime;
    const activity = { id: 1, name: 'Inspection', description: null, isArchived: false,
      schedule: { interval: 3, unit: 'weeks' as const, firstDueDate: '2027-03-01' }, nextDueDate: '2027-03-01' };
    render(<RuntimeContext.Provider value={value}><ActivityForm activity={activity} saved={vi.fn()} cancel={vi.fn()} /></RuntimeContext.Provider>);
    expect(screen.getByRole('spinbutton', { name: 'Repeat every' })).toHaveValue(3);
    expect(screen.getByLabelText(/^First due date/)).toHaveValue('2027-03-01');
    await userEvent.click(screen.getByRole('button', { name: 'Save activity' }));
    expect(updateActivity).toHaveBeenCalledWith(1, { name: 'Inspection', description: null,
      schedule: { interval: 3, unit: 'weeks', firstDueDate: '2027-03-01' } });
  });
  it('opens a named dialog with focused form controls', async () => {
    render(<TestProviders api={testApi()}><ActivityDialog saved={vi.fn()} close={vi.fn()} /></TestProviders>);
    expect(screen.getByRole('dialog', { name: 'Create activity' })).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Name' })).toHaveFocus());
  });
});