import { fireEvent, render, screen } from '@testing-library/react';
import { expect, it } from 'vitest';
import { AppRoutes } from '../App';
import { TestProviders, testApi } from '../test/helpers';

it('opens and edits a saved item from the equipment inventory', async () => {
  const api = testApi();
  const equipment = { id: 3, name: 'Furnace', manufacturerName: 'Example manufacturer', serialNumber: '123',
    purchaseDate: null, warrantyDate: null, warrantyDetails: null, notes: 'Basement' };
  api.listEquipmentPage.mockResolvedValueOnce({ items: [equipment], page: 1, pageSize: 20, totalCount: 1 });
  api.listEquipmentPage.mockResolvedValue({ items: [{ ...equipment, name: 'Main furnace' }], page: 1, pageSize: 20, totalCount: 1 });
  api.getEquipment.mockResolvedValue(equipment);
  api.updateEquipment.mockResolvedValue({ ...equipment, name: 'Main furnace' });
  render(<TestProviders api={api} path="/equipment"><AppRoutes /></TestProviders>);
  fireEvent.click(await screen.findByRole('link', { name: 'Furnace' }));
  const name = await screen.findByRole('textbox', { name: 'Equipment name' });
  expect(name).toHaveValue('Furnace');
  const warranty = screen.getByRole('textbox', { name: 'Warranty details' });
  expect(warranty).toHaveAttribute('maxLength', '150');
  fireEvent.change(warranty, { target: { value: 'w'.repeat(150) } });
  expect(screen.getByText('150/150')).toBeVisible();
  expect(screen.getByRole('textbox', { name: 'Additional information' })).toHaveValue('Basement');
  fireEvent.change(name, { target: { value: 'Main furnace' } });
  fireEvent.click(screen.getByRole('button', { name: 'Save equipment' }));
  expect(await screen.findByRole('link', { name: 'Main furnace' })).toBeVisible();
  expect(api.updateEquipment).toHaveBeenCalledWith(3, expect.objectContaining({ name: 'Main furnace', notes: 'Basement', warrantyDetails: 'w'.repeat(150) }));
});