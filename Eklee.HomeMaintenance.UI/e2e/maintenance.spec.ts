import { randomUUID } from 'node:crypto';
import { expect, test } from '@playwright/test';

test('creates equipment and an activity, then logs and reloads a completion', async ({ context, page, request }) => {
  const token = process.env.E2E_ACCESS_TOKEN;
  if (!token) throw new Error('E2E_ACCESS_TOKEN is required.');

  const unauthenticated = await request.get('/api/activities');
  expect(unauthenticated.status()).toBe(401);

  await context.route('http://127.0.0.1:8080/api/**', async route => {
    let response;
    try {
      response = await route.fetch({
        headers: { ...route.request().headers(), authorization: `Bearer ${token}` },
        maxRedirects: 0,
      });
    } catch {
      await route.abort();
      return;
    }
    await route.fulfill({ response });
  });

  const suffix = randomUUID().slice(0, 8);
  const equipment = `E2E Furnace ${suffix}`;
  const activity = `E2E Filter change ${suffix}`;
  const notes = 'Replaced the furnace filter.';
  const completedOn = '2026-01-15';

  await test.step('Create equipment and verify it after reload', async () => {
    await page.goto('/equipment');
    await page.getByRole('link', { name: 'Add equipment' }).click();
    await page.getByRole('textbox', { name: 'Equipment name' }).fill(equipment);
    await page.getByRole('button', { name: 'Save equipment' }).click();
    await expect(page.getByRole('link', { name: equipment, exact: true })).toBeVisible();
    await page.reload();
    await expect(page.getByRole('table', { name: 'Equipment' }).getByRole('link', { name: equipment, exact: true })).toBeVisible();
  });

  await test.step('Create a linked activity and verify it after reload', async () => {
    await page.getByRole('link', { name: 'Activities', exact: true }).click();
    const dialog = page.getByRole('dialog', { name: 'Create activity' });
    await expect(page.getByText('No activities found', { exact: true })).toBeAttached();
    await dialog.getByRole('textbox', { name: 'Name', exact: true }).fill(activity);
    await dialog.getByRole('combobox', { name: 'Equipment (optional)' }).selectOption({ label: equipment });
    await dialog.getByRole('button', { name: 'Create activity' }).click();
    await expect(page.getByRole('link', { name: activity, exact: true })).toBeVisible();
    await page.reload();
    const row = page.getByRole('row').filter({ has: page.getByRole('link', { name: activity, exact: true }) });
    await expect(row.getByRole('cell', { name: equipment, exact: true })).toBeVisible();
  });

  await test.step('Log a completion and verify its saved date and notes', async () => {
    await page.getByRole('button', { name: `Log completion for ${activity}` }).click();
    const dialog = page.getByRole('dialog', { name: 'Log completion' });
    await dialog.getByLabel('Completion date').fill(completedOn);
    await dialog.getByRole('textbox', { name: 'Notes (optional)' }).fill(notes);
    await dialog.getByRole('button', { name: 'Save entry' }).click();
    const historyButton = page.getByRole('button', { name: `View maintenance history for ${activity}` });
    await expect(historyButton).toBeVisible();
    await page.reload();
    await historyButton.click();
    const history = page.getByRole('dialog', { name: `Maintenance history for ${activity}` });
    const row = history.getByRole('row').filter({ hasText: notes });
    await expect(row.getByRole('cell', { name: completedOn, exact: true })).toBeVisible();
    await expect(row.getByRole('cell', { name: notes, exact: true })).toBeVisible();
  });
});