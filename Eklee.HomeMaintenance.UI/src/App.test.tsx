import { fireEvent, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { AppRoutes } from './App';
import { activity, TestProviders, testApi } from './test/helpers';
import { ApiError } from './services/errors';
import { localToday } from './services/validation';
import { AccessGate } from './auth/AccessGate';

const scheduledActivity = { ...activity, schedule: { interval: 1, unit: 'months' as const, firstDueDate: '2026-11-01' }, nextDueDate: '2026-11-01' };

function scheduledActivityApi() {
  const api = testApi();
  api.getActivity.mockResolvedValue(scheduledActivity);
  return api;
}

describe('application routes', () => {
  it('creates an integration key with independently selected permissions and shows it only once', async () => {
    const api = testApi();
    const user = userEvent.setup();
    const writeText = vi.spyOn(navigator.clipboard, 'writeText');
    const key = 'abc' + '1'.repeat(61);
    const metadata = { id: 1, name: 'homeapp', prefix: 'abc', createdAt: '2026-12-30T12:00:00Z',
      readActivities: false, readMaintenanceEntries: true, revoked: false };
    api.createIntegrationKey.mockResolvedValue({ key, metadata });
    api.listIntegrationKeys.mockResolvedValueOnce({ items: [], page: 1, pageSize: 20, totalCount: 0 })
      .mockResolvedValue({ items: [metadata], page: 1, pageSize: 20, totalCount: 1 });
    render(<TestProviders api={api} path="/settings/integrations"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('link', { name: 'Integrations' })).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Generate key' }));
    const form = within(await screen.findByRole('dialog', { name: 'Generate integration key' }));
    await user.type(form.getByRole('textbox', { name: 'Integration name' }), 'homeapp');
    const submit = form.getByRole('button', { name: 'Generate key' });
    const activities = form.getByRole('checkbox', { name: 'Activities' });
    const entries = form.getByRole('checkbox', { name: 'Maintenance Entries' });
    expect(activities).not.toBeChecked();
    expect(entries).not.toBeChecked();
    expect(submit).toBeDisabled();
    await user.click(activities);
    await user.click(entries);
    expect(activities).toBeChecked();
    expect(entries).toBeChecked();
    await user.click(activities);
    expect(entries).toBeChecked();
    await user.click(submit);
    expect(api.createIntegrationKey).toHaveBeenCalledWith({ name: 'homeapp', readActivities: false, readMaintenanceEntries: true });
    const confirmation = within(await screen.findByRole('dialog', { name: 'Integration key generated' }));
    expect(confirmation.getByText(/cannot be retrieved/)).toBeVisible();
    expect(confirmation.getByRole('textbox', { name: 'Integration key' })).toHaveValue(key);
    await user.click(confirmation.getByRole('button', { name: 'Copy key' }));
    expect(writeText).toHaveBeenCalledWith(key);
    await user.click(confirmation.getByRole('button', { name: 'Done' }));
    expect(await screen.findByRole('cell', { name: 'abc' })).toBeVisible();
    expect(screen.queryByDisplayValue(key)).not.toBeInTheDocument();
    writeText.mockRestore();
  });

  it('confirms revocation and keeps the metadata visible', async () => {
    const api = testApi();
    const user = userEvent.setup();
    const metadata = { id: 1, name: 'homeapp', prefix: 'abc', createdAt: '2026-12-30T12:00:00Z',
      readActivities: true, readMaintenanceEntries: true, revoked: false };
    const result = { items: [metadata], page: 1, pageSize: 20, totalCount: 1 };
    api.listIntegrationKeys.mockResolvedValueOnce(result).mockResolvedValue({ ...result, items: [{ ...metadata, revoked: true }] });
    render(<TestProviders api={api} path="/settings/integrations"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    await user.click(await screen.findByRole('button', { name: 'Revoke homeapp key (abc)' }));
    const dialog = within(await screen.findByRole('dialog', { name: 'Revoke integration key?' }));
    expect(api.revokeIntegrationKey).not.toHaveBeenCalled();
    await user.click(dialog.getByRole('button', { name: 'Revoke key' }));
    expect(api.revokeIntegrationKey).toHaveBeenCalledWith(1);
    expect(await screen.findByText('Revoked')).toBeVisible();
    expect(screen.getByRole('cell', { name: 'abc' })).toBeVisible();
    expect(screen.queryByRole('button', { name: /revoke/i })).not.toBeInTheDocument();
  });

  it('does not expose the integrations page or fetch keys for a member', async () => {
    const api = testApi();
    api.getAccess.mockResolvedValue({ role: 'Member', status: 'Approved' });
    render(<TestProviders api={api} path="/settings/integrations"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByText('Page not found')).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Integrations' })).not.toBeInTheDocument();
    expect(api.listIntegrationKeys).not.toHaveBeenCalled();
  });

  it('requires confirmation before deleting a backup and refreshes the list', async () => {
    const api = testApi();
    const user = userEvent.setup();
    const backup = { id: '1234567890123456789-0123456789abcdef0123456789abcdef.db', createdAt: '2026-12-12T10:00:00Z', size: 1024, kind: 'manual' as const, restoreSeries: '0.4', isVersionCompatible: false };
    api.listBackups.mockResolvedValueOnce([backup]).mockResolvedValue([]);
    render(<TestProviders api={api} path="/settings/backups"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByText('Restore on 0.4.x')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Restore' })).not.toBeInTheDocument();
    await user.click(await screen.findByRole('button', { name: 'Delete backup' }));
    let dialog = within(await screen.findByRole('dialog', { name: 'Delete this backup?' }));
    expect(dialog.getByText(/This action cannot be undone/)).toBeVisible();
    expect(api.deleteBackup).not.toHaveBeenCalled();
    await user.click(dialog.getByRole('button', { name: 'Cancel' }));
    expect(api.deleteBackup).not.toHaveBeenCalled();
    await user.click(screen.getByRole('button', { name: 'Delete backup' }));
    dialog = within(await screen.findByRole('dialog', { name: 'Delete this backup?' }));
    await user.click(dialog.getByRole('button', { name: 'Delete backup' }));
    expect(api.deleteBackup).toHaveBeenCalledWith(backup.id);
    expect(await screen.findByText('Backup deleted.')).toBeVisible();
    expect(await screen.findByText('No backups yet')).toBeVisible();
  });

  it('keeps the confirmation open when backup deletion fails', async () => {
    const api = testApi();
    const user = userEvent.setup();
    const backup = { id: '1234567890123456789-0123456789abcdef0123456789abcdef.db', createdAt: '2026-12-12T10:00:00Z', size: 1024, kind: 'rollback' as const, restoreSeries: null, isVersionCompatible: false };
    api.listBackups.mockResolvedValue([backup]);
    api.deleteBackup.mockRejectedValueOnce(new ApiError(503, 'Backup service unavailable.'));
    render(<TestProviders api={api} path="/settings/backups"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByText('Restore version unknown')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Restore' })).not.toBeInTheDocument();
    await user.click(await screen.findByRole('button', { name: 'Delete backup' }));
    const dialog = within(await screen.findByRole('dialog', { name: 'Delete this backup?' }));
    expect(dialog.getByText(/Before restore backup/)).toBeVisible();
    await user.click(dialog.getByRole('button', { name: 'Delete backup' }));
    expect(await dialog.findByText('Backup service unavailable.')).toBeVisible();
    expect(api.listBackups).toHaveBeenCalledTimes(1);
    await user.click(dialog.getByRole('button', { name: 'Cancel' }));
    expect(screen.getByRole('button', { name: 'Delete backup' })).toBeVisible();
  });

  it('lets the Admin create and confirm a restore from Settings', async () => {
    const api = testApi();
    const user = userEvent.setup();
    const backup = { id: '1234567890123456789-0123456789abcdef0123456789abcdef.db', createdAt: '2026-12-12T10:00:00Z', size: 1024, kind: 'manual' as const, restoreSeries: '0.5', isVersionCompatible: true };
    api.listBackups.mockResolvedValue([backup]);
    render(<TestProviders api={api} path="/settings/backups"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('heading', { name: 'Backups' })).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Create backup' }));
    expect(api.createBackup).toHaveBeenCalledTimes(1);
    await user.click(await screen.findByRole('button', { name: 'Restore' }));
    const dialog = within(await screen.findByRole('dialog', { name: 'Restore this backup?' }));
    expect(dialog.getByText(/Current data will be replaced/)).toBeVisible();
    await user.click(dialog.getByRole('button', { name: 'Restore backup' }));
    expect(api.restoreBackup).toHaveBeenCalledWith(backup.id);
    expect(await screen.findByText('Backup restored.')).toBeVisible();
  });

  it('lets the Admin set and remove a masked SAS while backups are unavailable', async () => {
    const api = testApi();
    const user = userEvent.setup();
    const destination = 'https://account.blob.core.windows.net/backups';
    api.getBackupSas.mockResolvedValueOnce({ configured: false, containerUrl: null, canDelete: true })
      .mockResolvedValueOnce({ configured: true, containerUrl: destination, canDelete: false });
    api.listBackups.mockRejectedValueOnce(new ApiError(503, 'Backup service unavailable.'));
    api.saveBackupSas.mockRejectedValueOnce(new ApiError(422, 'The SAS has expired.'));
    render(<TestProviders api={api} path="/settings/backups"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByText('Backup service unavailable.')).toBeVisible();
    await user.click(await screen.findByRole('button', { name: 'Add SAS' }));
    const input = screen.getByLabelText(/SAS connection string/);
    expect(input).toHaveAttribute('type', 'password');
    await user.type(input, 'expired-fixture');
    await user.click(screen.getByRole('button', { name: 'Save SAS' }));
    expect(await screen.findByText('The SAS has expired.')).toBeVisible();
    expect(input).toHaveValue('expired-fixture');
    await user.clear(input);
    await user.type(input, 'replacement-fixture');
    await user.click(screen.getByRole('button', { name: 'Save SAS' }));
    expect(api.saveBackupSas).toHaveBeenLastCalledWith('replacement-fixture');
    expect(await screen.findByText(destination)).toBeVisible();
    expect(screen.queryByLabelText(/SAS connection string/)).not.toBeInTheDocument();
    expect(await screen.findByText('No backups yet')).toBeVisible();

    await user.click(screen.getByRole('button', { name: 'Remove SAS' }));
    const dialog = within(await screen.findByRole('dialog', { name: 'Remove backup SAS?' }));
    expect(api.removeBackupSas).not.toHaveBeenCalled();
    await user.click(dialog.getByRole('button', { name: 'Remove SAS' }));
    expect(await screen.findByText('Backup SAS removed.')).toBeVisible();
    expect(await screen.findByRole('button', { name: 'Add SAS' })).toBeVisible();
  });

  it('does not expose backups to members', async () => {
    const api = testApi();
    api.getAccess.mockResolvedValue({ role: 'Member', status: 'Approved' });
    render(<TestProviders api={api} path="/settings/backups"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeVisible();
    expect(api.listBackups).not.toHaveBeenCalled();
    expect(api.getBackupSas).not.toHaveBeenCalled();
  });

  it.each([['Admin', false], ['Member', true]] as const)('hides Database for %s without the required access', async (role, devMode) => {
    const api = testApi();
    api.getAccess.mockResolvedValue({ role, devMode, status: role === 'Member' ? 'Approved' : null });
    render(<TestProviders api={api} path="/settings/database"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Database' })).not.toBeInTheDocument();
    expect(api.getMigrations).not.toHaveBeenCalled();
  });

  it('requires confirmation and lets the Admin push or roll back from the new tip', async () => {
    const api = testApi();
    const user = userEvent.setup();
    const older = '20261203000000';
    const latest = '20261204000000';
    const full = { applied: [older, latest], rollbackVersion: latest, pushVersion: null };
    api.getAccess.mockResolvedValue({ role: 'Admin', status: null, devMode: true });
    api.getMigrations.mockResolvedValueOnce(full)
      .mockResolvedValueOnce({ applied: [older], rollbackVersion: older, pushVersion: latest })
      .mockResolvedValue(full);
    render(<TestProviders api={api} path="/settings/database"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('link', { name: 'Database', current: 'page' })).toBeVisible();
    await user.click(within(await screen.findByRole('row', { name: new RegExp(latest) })).getByRole('button', { name: 'Rollback' }));
    const dialog = within(await screen.findByRole('dialog', { name: `Roll back migration ${latest}?` }));
    expect(dialog.getByText(/permanently delete data/)).toBeVisible();
    await user.click(dialog.getByRole('button', { name: 'Cancel' }));
    expect(api.changeMigration).not.toHaveBeenCalled();
    await user.click(screen.getByRole('button', { name: 'Rollback' }));
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Confirm rollback' }));
    expect(api.changeMigration).toHaveBeenCalledWith(latest, 'rollback');

    const current = within(await screen.findByRole('row', { name: new RegExp(`${older}.*Rollback`) }));
    await user.click(current.getByRole('button', { name: `Push ${latest}` }));
    expect(api.changeMigration).toHaveBeenLastCalledWith(latest, 'push');
    expect(await screen.findByRole('row', { name: new RegExp(`${latest}.*Rollback`) })).toBeVisible();
  });

  it('only exposes Users navigation and route to the Admin', async () => {
    const api = testApi();
    api.getAccess.mockResolvedValue({ role: 'Member', status: 'Approved' });
    render(<TestProviders api={api} path="/settings/users"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Users' })).not.toBeInTheDocument();
    expect(api.listAccessRequests).not.toHaveBeenCalled();
  });
  it('redirects the old Users route to the Settings section for the Admin', async () => {
    const api = testApi();
    render(<TestProviders api={api} path="/users"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('heading', { name: 'Users' })).toBeVisible();
    expect(within(screen.getByRole('navigation', { name: 'Settings sections' })).getByRole('link', { name: 'Users', current: 'page' })).toHaveAttribute('href', '/settings/users');
    expect(within(screen.getByRole('navigation', { name: 'Main navigation' })).queryByRole('link', { name: 'Users' })).not.toBeInTheDocument();
    expect(api.listAccessRequests).toHaveBeenCalled();
  });
  it.each([['Member', true], ['Admin', false]] as const)('restricts reminder settings for %s when access or feature is missing', async (role, enabled) => {
    const api = testApi();
    api.getAccess.mockResolvedValue({ role, status: role === 'Member' ? 'Approved' : null });
    api.getReminderStatus.mockResolvedValue({ enabled, smtpConfigured: false });
    render(<TestProviders api={api} path="/settings/smtp"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeVisible();
    if (role === 'Member') expect(screen.queryByRole('link', { name: 'Settings' })).not.toBeInTheDocument();
    else expect(screen.getByRole('link', { name: 'Settings' })).toBeVisible();
    expect(api.listJobs).not.toHaveBeenCalled();
    expect(api.getSmtp).not.toHaveBeenCalled();
  });
  it('opens Users in Settings when reminders are disabled', async () => {
    const api = testApi();
    api.getReminderStatus.mockResolvedValue({ enabled: false, smtpConfigured: false });
    render(<TestProviders api={api} path="/settings"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('heading', { name: 'Users' })).toBeVisible();
    const sections = within(screen.getByRole('navigation', { name: 'Settings sections' }));
    expect(sections.getByRole('link', { name: 'Users', current: 'page' })).toBeVisible();
    expect(sections.queryByRole('link', { name: 'Jobs' })).not.toBeInTheDocument();
    expect(sections.queryByRole('link', { name: 'SMTP settings' })).not.toBeInTheDocument();
    expect(api.listAccessRequests).toHaveBeenCalled();
  });
  it('keeps Users accessible when reminder status fails', async () => {
    const api = testApi();
    api.getReminderStatus.mockRejectedValue(new ApiError(503, 'Unavailable'));
    render(<TestProviders api={api} path="/settings/users"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('heading', { name: 'Users' })).toBeVisible();
    expect(api.listAccessRequests).toHaveBeenCalled();
  });
  it('refreshes Jobs history after a manual run and never prefills the SMTP secret', async () => {
    const api = testApi();
    const user = userEvent.setup();
    const smtp = { server: 'mail.example.test', username: 'operator', sender: 'sender@example.test', recipient: 'recipient@example.test', port: 2525 };
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: true });
    api.getSmtp.mockResolvedValue(smtp);
    api.saveSmtp.mockResolvedValue(smtp);
    api.listJobs.mockResolvedValueOnce({ items: [], totalCount: 0, page: 1, pageSize: 20 }).mockResolvedValue({
      items: [{ id: 1, name: 'Email reminders', trigger: 'Manual', startedAt: '2026-12-05T14:00:00Z', finishedAt: '2026-12-05T14:00:00Z', status: 'Skipped', outcome: 'No reminders were ready to send.' }],
      totalCount: 1, page: 1, pageSize: 20,
    });
    render(<TestProviders api={api} path="/settings"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('link', { name: 'Settings' })).toBeVisible();
    expect(await screen.findByText('No job executions')).toBeVisible();
    const sections = within(screen.getByRole('navigation', { name: 'Settings sections' }));
    expect(sections.getByRole('link', { name: 'Jobs', current: 'page' })).toBeVisible();
    expect(api.getSmtp).not.toHaveBeenCalled();
    await user.click(screen.getByRole('button', { name: 'Trigger now' }));
    expect(await screen.findByRole('cell', { name: 'Skipped' })).toBeVisible();
    expect(api.triggerJobs).toHaveBeenCalledTimes(1);
    await user.click(sections.getByRole('link', { name: 'Users' }));
    expect(await screen.findByRole('heading', { name: 'Users' })).toBeVisible();
    expect(sections.getByRole('link', { name: 'Users', current: 'page' })).toBeVisible();
    await user.click(sections.getByRole('link', { name: 'Jobs' }));
    expect(await screen.findByRole('cell', { name: 'Skipped' })).toBeVisible();
    await user.click(sections.getByRole('link', { name: 'SMTP settings' }));
    expect(sections.getByRole('link', { name: 'SMTP settings', current: 'page' })).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Trigger now' })).not.toBeInTheDocument();
    const password = await screen.findByLabelText('Replacement secret (optional)');
    expect(password).toHaveValue('');
    expect(screen.getByRole('textbox', { name: /SMTP server$/ })).toHaveValue(smtp.server);
    expect(screen.getByRole('spinbutton', { name: /SMTP server port/ })).toHaveValue(2525);
    await user.click(screen.getByRole('button', { name: 'Save SMTP settings' }));
    expect(api.saveSmtp).toHaveBeenLastCalledWith(smtp);
    await user.type(password, 'test-rotation');
    await user.click(screen.getByRole('button', { name: 'Save SMTP settings' }));
    expect(api.saveSmtp).toHaveBeenLastCalledWith({ ...smtp, secret: 'test-rotation' });
    expect(password).toHaveValue('');
  });
  it('redirects the previous Jobs URL into Settings', async () => {
    const api = testApi();
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: false });
    render(<TestProviders api={api} path="/jobs"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByRole('link', { name: 'Jobs', current: 'page' })).toHaveAttribute('href', '/settings/jobs');
  });
  it('adds and removes SMTP recipients up to the five-address limit', async () => {
    const api = testApi();
    const user = userEvent.setup();
    const smtp = { server: 'mail.example.test', username: 'operator', sender: 'sender@example.test', recipient: 'one@example.test,two@example.test', port: 587 };
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: true });
    api.getSmtp.mockResolvedValue(smtp);
    api.saveSmtp.mockResolvedValue(smtp);
    render(<TestProviders api={api} path="/settings/smtp"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    expect(await screen.findByLabelText(/Recipient email 1/)).toHaveValue('one@example.test');
    expect(screen.getByLabelText(/Recipient email 2/)).toHaveValue('two@example.test');
    const add = screen.getByRole('button', { name: 'Add recipient email' });
    for (const [index, address] of ['three@example.test', 'four@example.test', 'five@example.test'].entries()) {
      await user.click(add);
      await user.type(screen.getByLabelText(new RegExp(`Recipient email ${index + 3}`)), address);
    }
    expect(add).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Remove recipient email 2' }));
    expect(add).toBeEnabled();
    expect(screen.getByLabelText(/Recipient email 2/)).toHaveValue('three@example.test');
    await user.click(screen.getByRole('button', { name: 'Save SMTP settings' }));
    expect(api.saveSmtp).toHaveBeenCalledWith({ ...smtp, recipient: 'one@example.test,three@example.test,four@example.test,five@example.test' });
  });
  it('requires each recipient to be one valid email address', async () => {
    const api = testApi();
    const user = userEvent.setup();
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: true });
    api.getSmtp.mockResolvedValue({ server: 'mail.example.test', username: 'operator', sender: 'sender@example.test', recipient: 'one@example.test', port: 587 });
    render(<TestProviders api={api} path="/settings/smtp"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    const first = await screen.findByLabelText(/Recipient email 1/);
    expect(screen.getByRole('button', { name: 'Remove recipient email 1' })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Add recipient email' }));
    await user.click(screen.getByRole('button', { name: 'Save SMTP settings' }));
    expect(api.saveSmtp).not.toHaveBeenCalled();
    await user.type(screen.getByLabelText(/Recipient email 2/), 'two@example.test');
    fireEvent.change(first, { target: { value: 'one@example.test,another@example.test' } });
    await user.click(screen.getByRole('button', { name: 'Save SMTP settings' }));
    expect(api.saveSmtp).not.toHaveBeenCalled();
    expect(screen.queryByLabelText(/Recipient email 3/)).not.toBeInTheDocument();
  });
  it('defaults the SMTP port and saves an edited port without replacing the secret', async () => {
    const api = testApi();
    const user = userEvent.setup();
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: false });
    api.getSmtp.mockResolvedValue(null);
    const smtp = { server: 'mail.example.test', username: 'operator', sender: 'sender@example.test', recipient: 'one@example.test', port: 2525 };
    api.saveSmtp.mockResolvedValue(smtp);
    render(<TestProviders api={api} path="/settings/smtp"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    const port = await screen.findByRole('spinbutton', { name: /SMTP server port/ });
    expect(port).toHaveValue(587);
    const server = screen.getByRole('textbox', { name: /SMTP server$/ });
    expect(server).toHaveValue('');
    await user.type(screen.getByLabelText(/SMTP username/), smtp.username);
    await user.type(screen.getByLabelText(/Sender email/), smtp.sender);
    await user.type(screen.getByLabelText(/Recipient email 1/), smtp.recipient);
    await user.type(screen.getByLabelText(/SMTP secret/), 'test-secret');
    fireEvent.change(port, { target: { value: '2525' } });
    await user.click(screen.getByRole('button', { name: 'Save SMTP settings' }));
    expect(api.saveSmtp).not.toHaveBeenCalled();
    await user.type(server, smtp.server);
    await user.click(screen.getByRole('button', { name: 'Save SMTP settings' }));
    expect(api.saveSmtp).toHaveBeenLastCalledWith({ ...smtp, secret: 'test-secret' });
    api.saveSmtp.mockResolvedValue({ ...smtp, port: 587 });
    fireEvent.change(port, { target: { value: '587' } });
    await user.click(screen.getByRole('button', { name: 'Save SMTP settings' }));
    expect(api.saveSmtp).toHaveBeenLastCalledWith({ ...smtp, port: 587 });
  });
  it.each(['', '0', '65536', '587.5'])('blocks invalid SMTP port %s', async portValue => {
    const api = testApi();
    const user = userEvent.setup();
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: true });
    api.getSmtp.mockResolvedValue({ server: 'mail.example.test', username: 'operator', sender: 'sender@example.test', recipient: 'one@example.test', port: 587 });
    render(<TestProviders api={api} path="/settings/smtp"><AccessGate api={api}><AppRoutes /></AccessGate></TestProviders>);
    const port = await screen.findByRole('spinbutton', { name: /SMTP server port/ });
    fireEvent.change(port, { target: { value: portValue } });
    expect(screen.getByText('Enter a whole number from 1 to 65535.')).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Save SMTP settings' }));
    expect(api.saveSmtp).not.toHaveBeenCalled();
  });
  it.each([false, true])('gates reminder controls on SMTP readiness (%s)', async smtpConfigured => {
    const api = scheduledActivityApi();
    const user = userEvent.setup();
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured });
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    expect(await screen.findByRole('heading', { name: 'Activity one' })).toBeVisible();
    if (!smtpConfigured) {
      expect(screen.queryByRole('region', { name: 'Email reminders' })).not.toBeInTheDocument();
      expect(api.listReminders).not.toHaveBeenCalled();
      return;
    }
    await user.click(await screen.findByRole('button', { name: 'Add reminder' }));
    const dialog = within(screen.getByRole('dialog'));
    expect(dialog.getByRole('checkbox', { name: 'Recurring' })).not.toBeChecked();
    await user.click(dialog.getByRole('button', { name: 'Save reminder' }));
    expect(api.saveReminder).toHaveBeenCalledWith(1, null, { daysBefore: 0, localHour: 9, timeZone: 'America/New_York', recurring: false });
  });
  it('pauses saved reminders when switching to log only and resumes their controls when rescheduled', async () => {
    const api = scheduledActivityApi();
    const user = userEvent.setup();
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: true });
    api.listReminders.mockResolvedValue([{ id: 8, daysBefore: 2, localHour: 9, timeZone: 'America/Chicago', recurring: true,
      delivery: { dueDate: '2026-11-01', state: 'Sent', attemptHour: '2026-10-30T14:00:00Z' } }]);
    api.updateActivity.mockImplementation(async (_id, body) => {
      const saved = { ...activity, ...body, nextDueDate: body.schedule?.firstDueDate ?? null };
      api.getActivity.mockResolvedValue(saved);
      return saved;
    });
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    expect(await screen.findByRole('button', { name: 'Add reminder' })).toBeVisible();
    await user.click(screen.getByRole('checkbox', { name: 'Log only' }));
    await user.click(screen.getByRole('button', { name: 'Save activity' }));
    expect(await screen.findByText('Paused (log only)')).toBeVisible();
    expect(api.updateActivity).toHaveBeenCalledWith(1, expect.objectContaining({ schedule: null }));
    expect(screen.getByRole('checkbox', { name: 'Log only' })).toBeChecked();
    expect(screen.getByText('Next due: Not scheduled')).toBeVisible();
    const reminders = within(screen.getByRole('region', { name: 'Email reminders' }));
    expect(reminders.getByText('2 days before · 9:00 AM US Central')).toBeVisible();
    expect(reminders.getByRole('img', { name: 'Sent' })).toBeVisible();
    expect(reminders.queryByRole('button', { name: /Add|Edit|Duplicate/ })).not.toBeInTheDocument();
    await user.click(reminders.getByRole('button', { name: 'Remove reminder' }));
    await user.click(within(screen.getByRole('dialog', { name: 'Remove reminder' })).getByRole('button', { name: 'Cancel' }));
    expect(api.deleteReminder).not.toHaveBeenCalled();
    await user.click(screen.getByRole('checkbox', { name: 'Log only' }));
    fireEvent.change(screen.getByLabelText(/^First due date/), { target: { value: '2027-03-01' } });
    await user.click(screen.getByRole('button', { name: 'Save activity' }));
    expect(await screen.findByRole('button', { name: 'Duplicate reminder' })).toBeEnabled();
    expect(api.updateActivity).toHaveBeenLastCalledWith(1, expect.objectContaining({
      schedule: { interval: 1, unit: 'months', firstDueDate: '2027-03-01' },
    }));
    expect(screen.getByRole('img', { name: 'Sent' })).toBeVisible();
    expect(screen.queryByText('Paused (log only)')).not.toBeInTheDocument();
    expect(api.saveReminder).not.toHaveBeenCalled();
  });
  it('keeps reminders paused when log-only save succeeds but reloading the activity fails', async () => {
    const api = scheduledActivityApi();
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: true });
    api.listReminders.mockResolvedValue([{ id: 8, daysBefore: 2, localHour: 9, timeZone: 'America/Chicago', recurring: true, delivery: null }]);
    api.updateActivity.mockImplementation(async (_id, body) => {
      api.getActivity.mockRejectedValue(new ApiError(503, 'Activity refresh failed.'));
      return { ...activity, ...body, nextDueDate: null };
    });
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    expect(await screen.findByRole('button', { name: 'Add reminder' })).toBeVisible();
    fireEvent.click(screen.getByRole('checkbox', { name: 'Log only' }));
    fireEvent.click(screen.getByRole('button', { name: 'Save activity' }));
    expect(await screen.findByText('Activity refresh failed.')).toBeVisible();
    expect(screen.getByText('Next due: Not scheduled')).toBeVisible();
    const reminders = within(screen.getByRole('region', { name: 'Email reminders' }));
    expect(reminders.getByText('Paused (log only)')).toBeVisible();
    expect(reminders.queryByRole('button', { name: /Add|Edit|Duplicate/ })).not.toBeInTheDocument();
    expect(reminders.getByRole('button', { name: 'Remove reminder' })).toBeEnabled();
  });
  it.each([[0, '12:00 AM'], [12, '12:00 PM'], [19, '7:00 PM'], [23, '11:00 PM']] as const)(
    'shows hour %s as %s in the reminder and selector', async (hour, label) => {
      const api = scheduledActivityApi();
      const user = userEvent.setup();
      api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: true });
      api.listReminders.mockResolvedValue([{ id: 1, daysBefore: 89, localHour: hour, timeZone: 'America/Chicago', recurring: false, delivery: null }]);
      render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
      expect(await screen.findByText(`89 days before · ${label} US Central`)).toBeVisible();
      await user.click(screen.getByRole('button', { name: 'Edit reminder' }));
      expect(within(screen.getByRole('dialog')).getByRole('combobox', { name: 'Local send hour' })).toHaveTextContent(label);
    },
  );
  it('saves recurrence and the selected 12-hour time as a numeric hour', async () => {
    const api = scheduledActivityApi();
    const user = userEvent.setup();
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: true });
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    await user.click(await screen.findByRole('button', { name: 'Add reminder' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Add reminder' }));
    await user.click(dialog.getByRole('combobox', { name: 'Local send hour' }));
    await user.click(screen.getByRole('option', { name: '7:00 PM' }));
    await user.click(dialog.getByRole('checkbox', { name: 'Recurring' }));
    await user.click(dialog.getByRole('button', { name: 'Save reminder' }));
    expect(api.saveReminder).toHaveBeenCalledWith(1, null, { daysBefore: 0, localHour: 19, timeZone: 'America/New_York', recurring: true });
  });
  it.each([
    ['Claimed', 'Delivery in progress or uncertain'],
    ['Sent', 'Sent'],
    ['Retry', 'Delivery failed (temporary error)'],
    ['Failed', 'Delivery failed'],
  ] as const)('shows %s delivery and prevents editing', async (state, label) => {
    const api = scheduledActivityApi();
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: true });
    api.listReminders.mockResolvedValue([{ id: 1, daysBefore: 89, localHour: 19, timeZone: 'America/Chicago', recurring: false,
      delivery: { dueDate: '2027-03-04', state, attemptHour: state === 'Retry' ? '2026-12-06T02:00:00Z' : '2026-12-06T01:00:00Z' } }]);
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    if (state !== 'Claimed') {
      const icon = await screen.findByRole('img', { name: label });
      expect(icon).toBeVisible();
      expect(screen.getByText(`${state === 'Sent' ? 'Sent attempt' : 'Attempted'} 2026-12-05 · ${state === 'Retry' ? '8:00' : '7:00'} PM US Central`)).toBeVisible();
      await userEvent.setup().hover(icon);
      expect(await screen.findByRole('tooltip', { name: label })).toBeVisible();
    } else {
      expect(await screen.findByText(`${label} · Due 2027-03-04`)).toBeVisible();
    }
    expect(screen.getByRole('button', { name: 'Edit reminder' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Duplicate reminder' })).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Remove reminder' })).toBeEnabled();
  });
  it('allows editing a reminder without delivery attempts', async () => {
    const api = scheduledActivityApi();
    const user = userEvent.setup();
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: true });
    api.listReminders.mockResolvedValue([{ id: 1, daysBefore: 89, localHour: 19, timeZone: 'America/Chicago', recurring: false, delivery: null }]);
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    await user.click(await screen.findByRole('button', { name: 'Edit reminder' }));
    expect(screen.getByRole('dialog', { name: 'Edit reminder' })).toBeVisible();
  });
  it('duplicates a locked reminder as a new prefilled reminder', async () => {
    const api = scheduledActivityApi();
    const user = userEvent.setup();
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: true });
    api.listReminders.mockResolvedValue([{ id: 1, daysBefore: 89, localHour: 19, timeZone: 'America/Chicago', recurring: true,
      delivery: { dueDate: '2027-03-04', state: 'Failed', attemptHour: '2026-12-06T01:00:00Z' } }]);
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    await user.click(await screen.findByRole('button', { name: 'Duplicate reminder' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Add reminder' }));
    expect(dialog.getByRole('spinbutton', { name: 'Days before due date' })).toHaveValue(89);
    expect(dialog.getByRole('combobox', { name: 'Local send hour' })).toHaveTextContent('7:00 PM');
    expect(dialog.getByRole('combobox', { name: 'Time zone' })).toHaveTextContent('US Central');
    expect(dialog.getByRole('checkbox', { name: 'Recurring' })).toBeChecked();
    await user.click(dialog.getByRole('button', { name: 'Save reminder' }));
    expect(api.saveReminder).toHaveBeenCalledWith(1, null, { daysBefore: 89, localHour: 19, timeZone: 'America/Chicago', recurring: true });
  });
  it('disables duplication at the reminder limit', async () => {
    const api = scheduledActivityApi();
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: true });
    api.listReminders.mockResolvedValue(Array.from({ length: 5 }, (_, index) => ({
      id: index + 1, daysBefore: index, localHour: 9, timeZone: 'America/Chicago', recurring: false, delivery: null,
    })));
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    expect(await screen.findByRole('button', { name: 'Add reminder' })).toBeDisabled();
    expect(screen.getAllByRole('button', { name: 'Duplicate reminder' })).toHaveLength(5);
    expect(screen.getAllByRole('button', { name: 'Duplicate reminder' }).every(button => button.hasAttribute('disabled'))).toBe(true);
  });
  it('refreshes delivery status when saving an out-of-date reminder fails', async () => {
    const api = scheduledActivityApi();
    const user = userEvent.setup();
    const reminder = { id: 1, daysBefore: 89, localHour: 19, timeZone: 'America/Chicago', recurring: false, delivery: null };
    api.getReminderStatus.mockResolvedValue({ enabled: true, smtpConfigured: true });
    api.listReminders.mockResolvedValueOnce([reminder]).mockResolvedValue([{ ...reminder,
      delivery: { dueDate: '2027-03-04', state: 'Sent', attemptHour: '2026-12-06T01:00:00Z' } }]);
    api.saveReminder.mockRejectedValue(new ApiError(409, 'Conflict'));
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    await user.click(await screen.findByRole('button', { name: 'Edit reminder' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Save reminder' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Check its delivery status and SMTP settings.');
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancel' }));
    expect(await screen.findByText('Sent attempt 2026-12-05 · 7:00 PM US Central')).toBeVisible();
    expect(screen.getByRole('button', { name: 'Edit reminder' })).toBeDisabled();
  });
  it.each(['/missing', '/activities/not-an-id', '/maintenance-entries', '/maintenance-entries/new', '/maintenance-entries/12'])('rejects %s without requesting private records', path => {
    const api = testApi();
    render(<TestProviders api={api} path={path}><AppRoutes /></TestProviders>);
    expect(screen.getByRole('heading', { name: 'Page not found' })).toBeInTheDocument();
    expect(api.getActivity).not.toHaveBeenCalled();
    expect(api.getEntry).not.toHaveBeenCalled();
    expect(api.listEntries).not.toHaveBeenCalled();
    expect(screen.queryByRole('link', { name: 'Maintenance History' })).not.toBeInTheDocument();
  });
  it('shows missing activity and retry instead of an empty editor', async () => {
    const api = testApi();
    api.getActivity.mockRejectedValue(new ApiError(404, 'This record no longer exists.'));
    render(<TestProviders api={api} path="/activities/12"><AppRoutes /></TestProviders>);
    expect(await screen.findByText('This record no longer exists.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Save activity' })).not.toBeInTheDocument();
  });
  it('logs a completion and refreshes the next due date without opening history', async () => {
    const api = testApi();
    const user = userEvent.setup();
    api.getActivity.mockResolvedValueOnce(scheduledActivity).mockResolvedValue({ ...scheduledActivity, nextDueDate: '2026-12-08' });
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    expect(await screen.findByRole('textbox', { name: 'Name' })).toHaveValue('Activity one');
    expect(screen.getByRole('spinbutton', { name: 'Repeat every' })).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Log completion' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Log completion' }));
    expect(dialog.getByRole('textbox', { name: 'Activity' })).toHaveValue('Activity one');
    const date = dialog.getByLabelText(/Completion date/);
    expect(date).toHaveValue(localToday());
    fireEvent.change(date, { target: { value: '2026-11-08' } });
    await user.click(dialog.getByRole('button', { name: 'Save entry' }));
    expect(await screen.findByText('2026-12-08')).toBeVisible();
    expect(api.createEntry).toHaveBeenCalledExactlyOnceWith({ activityId: 1, maintenanceDate: '2026-11-08', notes: null });
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Activity log' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Maintenance History' })).not.toBeInTheDocument();
    expect(api.listEntries).not.toHaveBeenCalled();
  });
  it('can cancel completion without writing an entry or leaving the activity', async () => {
    const api = testApi();
    const user = userEvent.setup();
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    await user.click(await screen.findByRole('button', { name: 'Log completion' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Activity one' })).toBeVisible();
    expect(api.createEntry).not.toHaveBeenCalled();
  });
  it('does not offer completion for archived activities', async () => {
    const api = testApi();
    api.getActivity.mockResolvedValue({ ...activity, isArchived: true });
    render(<TestProviders api={api} path="/activities/1"><AppRoutes /></TestProviders>);
    expect(await screen.findByText('Archived')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Log completion' })).not.toBeInTheDocument();
  });
});