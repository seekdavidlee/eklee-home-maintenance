import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Users } from './Users';
import { TestProviders, testApi } from '../test/helpers';

describe('user management', () => {
  it('shows declined identities and approves the existing request', async () => {
    const api = testApi();
    api.listAccessRequests.mockImplementation(async (status: string) => ({
      items: status === 'Declined' ? [{ id: 8, tenantId: 'tenant', objectId: 'stable-object-id', displayName: null, displayAddress: null, status: 'Declined' }] : [],
      page: 1, pageSize: 20, totalCount: status === 'Declined' ? 1 : 0,
    }));
    const user = userEvent.setup();
    render(<TestProviders api={api}><Users /></TestProviders>);
    await user.click(screen.getByRole('tab', { name: 'Declined' }));
    expect(await screen.findByText('stable-object-id')).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Approve' }));
    expect(api.decideAccess).toHaveBeenCalledWith(8, 'approve');
  });

  it('confirms revocation before updating access', async () => {
    const api = testApi();
    api.listAccessRequests.mockImplementation(async (status: string) => ({
      items: status === 'Approved' ? [{ id: 5, tenantId: 'tenant', objectId: 'object-id', displayName: 'Member', displayAddress: null, status: 'Approved' }] : [],
      page: 1, pageSize: 20, totalCount: status === 'Approved' ? 1 : 0,
    }));
    const user = userEvent.setup();
    render(<TestProviders api={api}><Users /></TestProviders>);
    await user.click(screen.getByRole('tab', { name: 'Approved' }));
    await user.click(await screen.findByRole('button', { name: 'Revoke' }));
    expect(api.decideAccess).not.toHaveBeenCalled();
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Revoke access' }));
    expect(api.decideAccess).toHaveBeenCalledWith(5, 'revoke');
  });
});