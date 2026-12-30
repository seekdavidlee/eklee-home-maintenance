import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, it } from 'vitest';
import { ApiError } from '../services/errors';
import { TestProviders, testApi } from '../test/helpers';
import { Jobs } from './Jobs';

it('changes scheduler mode without disabling manual runs and reports unconfirmed saves', async () => {
  const api = testApi();
  const user = userEvent.setup();
  let enabled = false;
  api.getScheduler.mockImplementation(async () => ({ enabled, interval: 5, unit: 'minutes' }));
  api.saveScheduler.mockImplementation(async next => ({ enabled: enabled = next.enabled, interval: 5, unit: 'minutes' }));
  render(<TestProviders api={api}><Jobs /></TestProviders>);

  const scheduler = await screen.findByRole('switch', { name: 'In-container scheduler' });
  expect(scheduler).not.toBeChecked();
  await user.click(scheduler);
  await waitFor(() => expect(scheduler).toBeChecked());
  expect(api.saveScheduler).toHaveBeenLastCalledWith({ enabled: true });
  api.saveScheduler.mockRejectedValueOnce(new ApiError(503, 'Unavailable'));
  await user.click(scheduler);
  expect(await screen.findByText('The scheduler change could not be confirmed.')).toBeVisible();
  expect(scheduler).toBeChecked();
  await waitFor(() => expect(scheduler).toBeEnabled());
  await user.click(scheduler);
  await waitFor(() => expect(scheduler).not.toBeChecked());
  expect(api.saveScheduler).toHaveBeenLastCalledWith({ enabled: false });
  await user.click(screen.getByRole('button', { name: 'Trigger now' }));
  expect(api.triggerJobs).toHaveBeenCalledOnce();
});

it('displays the default interval and saves only valid cadence changes', async () => {
  const api = testApi();
  const user = userEvent.setup();
  api.saveScheduler.mockImplementation(async next => {
    const saved = { enabled: next.enabled, interval: next.interval ?? 5, unit: next.unit ?? 'minutes' };
    api.getScheduler.mockResolvedValue(saved);
    return saved;
  });
  render(<TestProviders api={api}><Jobs /></TestProviders>);

  const interval = await screen.findByRole('spinbutton', { name: 'Check interval' });
  const unit = screen.getByRole('combobox', { name: 'Interval unit' });
  const save = screen.getByRole('button', { name: 'Save interval' });
  expect(interval).toHaveValue(5);
  expect(unit).toHaveTextContent('Minutes');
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
  await user.click(save);
  await waitFor(() => expect(interval).toBeEnabled());
  expect(api.saveScheduler).toHaveBeenCalledExactlyOnceWith({ enabled: false, interval: 12, unit: 'hours' });
  expect(interval).toHaveValue(12);
  expect(unit).toHaveTextContent('Hours');
  expect(screen.getByRole('switch', { name: 'In-container scheduler' })).not.toBeChecked();
});