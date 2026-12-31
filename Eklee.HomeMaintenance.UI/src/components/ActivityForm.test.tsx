import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { AppRoutes } from '../App';
import { ActivityDialog, ActivityForm } from './ActivityForm';
import { RuntimeContext } from '../services/Runtime';
import type { Runtime } from '../services/Runtime';
import { ApiError } from '../services/errors';
import { TestProviders, testApi } from '../test/helpers';

function runtime(createActivity = vi.fn().mockResolvedValue({ id: 1, name: 'Inspection', description: null, isArchived: false })) {
  return { api: { ...testApi(), createActivity }, changed: vi.fn() } as unknown as Runtime;
}

function renderForm(value: Runtime, activity?: Parameters<typeof ActivityForm>[0]['activity']) {
  return render(<TestProviders api={value.api}><RuntimeContext.Provider value={value}>
    <ActivityForm activity={activity} saved={vi.fn()} cancel={vi.fn()} />
  </RuntimeContext.Provider></TestProviders>);
}

describe('shared activity form', () => {
  it('defaults the first due date to today and submits it', () => {
    vi.useFakeTimers();
    try {
      vi.setSystemTime(new Date(2027, 2, 1, 0, 30));
      const value = runtime();
      renderForm(value);
      expect(screen.getByLabelText(/^First due date/)).toHaveValue('2027-03-01');
      fireEvent.change(screen.getByRole('textbox', { name: 'Name' }), { target: { value: 'Inspection' } });
      fireEvent.submit(screen.getByRole('form', { name: 'Create activity' }));
      expect(value.api.createActivity).toHaveBeenCalledWith({ name: 'Inspection', description: null,
        schedule: { interval: 1, unit: 'months', firstDueDate: '2027-03-01' }, equipmentId: null });
    } finally {
      vi.useRealTimers();
    }
  });
  it('creates a log-only activity without schedule fields', async () => {
    const value = runtime();
    renderForm(value);
    await userEvent.type(screen.getByRole('textbox', { name: 'Name' }), 'Inspection');
    await userEvent.click(screen.getByRole('checkbox', { name: 'Log only' }));
    expect(screen.queryByRole('spinbutton', { name: 'Repeat every' })).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Interval unit')).not.toBeInTheDocument();
    expect(screen.queryByLabelText(/^First due date/)).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Create activity' }));
    expect(value.api.createActivity).toHaveBeenCalledWith({ name: 'Inspection', description: null, schedule: null, equipmentId: null });
  });
  it('validates nonblank names before requesting', async () => {
    const value = runtime();
    renderForm(value);
    await userEvent.click(screen.getByRole('button', { name: 'Create activity' }));
    expect(screen.getByText('A nonblank name is required.')).toBeInTheDocument();
    expect(value.api.createActivity).not.toHaveBeenCalled();
  });
  it('retains fields and safe server validation after failed save', async () => {
    const value = runtime(vi.fn().mockRejectedValue(new ApiError(422, 'Check fields.', { name: 'Name rejected.' })));
    renderForm(value);
    await userEvent.type(screen.getByRole('textbox', { name: 'Name' }), 'Inspection');
    fireEvent.change(screen.getByLabelText(/^First due date/), { target: { value: '2027-03-01' } });
    await userEvent.click(screen.getByRole('button', { name: 'Create activity' }));
    expect(await screen.findByText('Name rejected.')).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: 'Name' })).toHaveValue('Inspection');
  });
  it('disables duplicate writes and trims the submitted name', async () => {
    const createActivity = vi.fn().mockReturnValue(new Promise(() => {}));
    const value = runtime(createActivity);
    renderForm(value);
    await userEvent.type(screen.getByRole('textbox', { name: 'Name' }), ' Inspection ');
    fireEvent.change(screen.getByLabelText(/^First due date/), { target: { value: '2027-03-01' } });
    await userEvent.dblClick(screen.getByRole('button', { name: 'Create activity' }));
    expect(createActivity).toHaveBeenCalledTimes(1);
    expect(createActivity).toHaveBeenCalledWith({ name: 'Inspection', description: null, schedule: { interval: 1, unit: 'months', firstDueDate: '2027-03-01' }, equipmentId: null });
    expect(screen.getByRole('button', { name: 'Saving activity...' })).toBeDisabled();
  });
  it('requires a first due date and submits a recurring schedule', async () => {
    const value = runtime();
    renderForm(value);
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
      schedule: { interval: 3, unit: 'months', firstDueDate: '2027-03-01' }, equipmentId: null });
  });
  it('retains and updates an existing schedule', async () => {
    const updateActivity = vi.fn().mockResolvedValue({});
    const value = { api: { ...testApi(), updateActivity }, changed: vi.fn() } as unknown as Runtime;
    const activity = { id: 1, name: 'Inspection', description: null, isArchived: false,
      schedule: { interval: 3, unit: 'weeks' as const, firstDueDate: '2027-03-01' }, nextDueDate: '2027-03-01' };
    renderForm(value, activity);
    expect(screen.getByRole('spinbutton', { name: 'Repeat every' })).toHaveValue(3);
    expect(screen.getByLabelText(/^First due date/)).toHaveValue('2027-03-01');
    await userEvent.click(screen.getByRole('button', { name: 'Save activity' }));
    expect(updateActivity).toHaveBeenCalledWith(1, { name: 'Inspection', description: null,
      schedule: { interval: 3, unit: 'weeks', firstDueDate: '2027-03-01' }, equipmentId: null });
  });
  it('opens a named dialog with focused form controls', async () => {
    render(<TestProviders api={testApi()}><ActivityDialog saved={vi.fn()} close={vi.fn()} /></TestProviders>);
    expect(screen.getByRole('dialog', { name: 'Create activity' })).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Name' })).toHaveFocus());
  });
  it('creates and selects equipment without losing the activity draft', async () => {
    const api = testApi();
    api.listEquipment.mockResolvedValue([{ id: 2, name: 'Existing furnace' }]);
    api.createEquipment.mockResolvedValue({ id: 5, name: 'Water heater' });
    render(<TestProviders api={api} path="/activities"><AppRoutes /></TestProviders>);
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Create activity' }));
    await screen.findByRole('option', { name: 'Existing furnace' });
    fireEvent.change(screen.getByRole('textbox', { name: 'Name' }), { target: { value: 'Inspection' } });
    fireEvent.change(screen.getByRole('textbox', { name: 'Description (optional)' }), { target: { value: 'Check pressure' } });
    fireEvent.change(screen.getByRole('spinbutton', { name: 'Repeat every' }), { target: { value: '3' } });
    fireEvent.change(screen.getByLabelText(/^First due date/), { target: { value: '2027-03-01' } });
    await user.click(screen.getByRole('button', { name: 'Add equipment' }));
    expect(await screen.findByRole('heading', { name: 'Add equipment' })).toBeVisible();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Save equipment' }));
    expect(await screen.findByText('A nonblank equipment name is required.')).toBeVisible();
    fireEvent.change(screen.getByRole('textbox', { name: 'Equipment name' }), { target: { value: 'Water heater' } });
    fireEvent.change(screen.getByRole('textbox', { name: 'Serial number' }), { target: { value: '302' } });
    const notes = screen.getByRole('textbox', { name: 'Additional information' });
    expect(notes).toHaveAttribute('maxlength', '300');
    fireEvent.change(notes, { target: { value: 'Utility closet' } });
    await user.click(screen.getByRole('button', { name: 'Save equipment' }));
    expect(api.createEquipment).toHaveBeenCalledWith({ name: 'Water heater', serialNumber: '302', notes: 'Utility closet',
      manufacturerName: null, warrantyDate: null, warrantyDetails: null, purchaseDate: null });
    const dialog = await screen.findByRole('dialog', { name: 'Create activity' });
    expect(dialog).toBeVisible();
    expect(screen.getByRole('combobox', { name: 'Equipment (optional)' })).toHaveValue('5');
    expect(api.createActivity).not.toHaveBeenCalled();
    fireEvent.submit(screen.getByRole('form', { name: 'Create activity' }));
    expect(api.createActivity).toHaveBeenCalledWith({ name: 'Inspection', description: 'Check pressure', equipmentId: 5,
      schedule: { interval: 3, unit: 'months', firstDueDate: '2027-03-01' } });
  }, 15_000);
  it('returns to activity details on cancel with the log-only draft and old selection intact', async () => {
    const api = testApi();
    api.getActivity.mockResolvedValue({ id: 1, name: 'Inspection', equipmentId: 2, equipmentName: 'Furnace',
      schedule: { interval: 3, unit: 'weeks', firstDueDate: '2027-03-01' }, nextDueDate: '2027-03-01' });
    api.listEquipment.mockResolvedValue([{ id: 2, name: 'Furnace' }, { id: 3, name: 'Water heater' }]);
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    fireEvent.change(await screen.findByRole('textbox', { name: 'Name' }), { target: { value: 'Draft name' } });
    await screen.findByRole('option', { name: 'Water heater' });
    fireEvent.change(screen.getByRole('combobox', { name: 'Equipment (optional)' }), { target: { value: '3' } });
    fireEvent.click(screen.getByRole('checkbox', { name: 'Log only' }));
    fireEvent.click(screen.getByRole('button', { name: 'Add equipment' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Cancel' }));
    expect(await screen.findByRole('textbox', { name: 'Name' })).toHaveValue('Draft name');
    expect(screen.getByRole('checkbox', { name: 'Log only' })).toBeChecked();
    expect(screen.queryByLabelText(/^First due date/)).not.toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('combobox', { name: 'Equipment (optional)' })).toHaveValue('3'));
    expect(api.createEquipment).not.toHaveBeenCalled();
  });
  it('shows details for linked equipment and lets an edit clear the link', async () => {
    const api = testApi();
    api.listEquipment.mockResolvedValue([{ id: 2, name: 'Furnace', notes: 'Utility closet' }]);
    const activity = { id: 1, name: 'Inspection', description: null, isArchived: false,
      schedule: { interval: 3, unit: 'weeks' as const, firstDueDate: '2027-03-01' }, nextDueDate: '2027-03-01',
      equipmentId: 2, equipmentName: 'Furnace' };
    render(<TestProviders api={api}><ActivityDialog activity={activity} saved={vi.fn()} close={vi.fn()} /></TestProviders>);
    const select = screen.getByRole('combobox', { name: 'Equipment (optional)' });
    expect(select).toHaveValue('2');
    const details = await screen.findByText('Equipment details');
    fireEvent.click(details);
    expect(screen.getByText('Utility closet')).toBeVisible();
    fireEvent.change(select, { target: { value: '' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save activity' }));
    expect(api.updateActivity).toHaveBeenCalledWith(1, expect.objectContaining({ equipmentId: null }));
  });
});