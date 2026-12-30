import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, it } from 'vitest';
import { ApiError } from '../services/errors';
import { TestProviders, testApi } from '../test/helpers';
import { Jobs } from './Jobs';

it('shows saved settings and discards edits on cancel without affecting manual runs', async () => {
  const api = testApi();
  const user = userEvent.setup();
  render(<TestProviders api={api}><Jobs /></TestProviders>);

  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'Scheduler settings' }));
  const dialog = within(screen.getByRole('dialog', { name: 'Scheduler settings' }));
  expect(await dialog.findByText('In-container scheduler: Disabled')).toBeVisible();
  expect(dialog.getByText('Check interval: 5 minutes')).toBeVisible();
  expect(dialog.queryByRole('spinbutton')).not.toBeInTheDocument();
  await user.click(dialog.getByRole('button', { name: 'Edit' }));
  await user.click(dialog.getByRole('switch', { name: 'In-container scheduler' }));
  const interval = dialog.getByRole('spinbutton', { name: 'Check interval' });
  await user.clear(interval);
  await user.type(interval, '9');
  await user.click(dialog.getByRole('button', { name: 'Cancel' }));
  expect(dialog.getByText('In-container scheduler: Disabled')).toBeVisible();
  expect(dialog.getByText('Check interval: 5 minutes')).toBeVisible();
  expect(api.saveScheduler).not.toHaveBeenCalled();

  await user.click(dialog.getByRole('button', { name: 'Close' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  await user.click(screen.getByRole('button', { name: 'Trigger now' }));
  expect(api.triggerJobs).toHaveBeenCalledOnce();
});

it('validates the draft, retains it on failure, and shows the saved configuration after retry', async () => {
  const api = testApi();
  const user = userEvent.setup();
  const updated = { enabled: true, interval: 12, unit: 'hours' } as const;
  api.saveScheduler.mockRejectedValueOnce(new ApiError(503, 'Unavailable')).mockImplementationOnce(async () => {
    api.getScheduler.mockResolvedValue(updated);
    return updated;
  });
  render(<TestProviders api={api}><Jobs /></TestProviders>);

  await user.click(screen.getByRole('button', { name: 'Scheduler settings' }));
  const dialog = within(screen.getByRole('dialog', { name: 'Scheduler settings' }));
  await user.click(await dialog.findByRole('button', { name: 'Edit' }));
  const interval = dialog.getByRole('spinbutton', { name: 'Check interval' });
  const unit = dialog.getByRole('combobox', { name: 'Interval unit' });
  const scheduler = dialog.getByRole('switch', { name: 'In-container scheduler' });
  const save = dialog.getByRole('button', { name: 'Save' });
  expect(save).toBeDisabled();
  await user.clear(interval);
  await user.type(interval, '721');
  expect(save).toBeDisabled();
  await user.click(unit);
  await user.click(screen.getByRole('option', { name: 'Hours' }));
  expect(save).toBeDisabled();
  await user.clear(interval);
  await user.type(interval, '1.5');
  expect(save).toBeDisabled();
  expect(api.saveScheduler).not.toHaveBeenCalled();

  await user.clear(interval);
  await user.type(interval, '12');
  await user.click(scheduler);
  await user.click(save);
  expect(await dialog.findByText('The scheduler change could not be confirmed.')).toBeVisible();
  expect(interval).toHaveValue(12);
  expect(unit).toHaveTextContent('Hours');
  expect(scheduler).toBeChecked();
  expect(api.saveScheduler).toHaveBeenCalledExactlyOnceWith(updated);

  await user.click(save);
  expect(await dialog.findByText('In-container scheduler: Enabled')).toBeVisible();
  expect(dialog.getByText('Check interval: 12 hours')).toBeVisible();
  expect(dialog.queryByRole('spinbutton')).not.toBeInTheDocument();
  expect(api.saveScheduler).toHaveBeenCalledTimes(2);
  expect(api.saveScheduler).toHaveBeenLastCalledWith(updated);
});