import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { Form, Formik } from 'formik';
import { ThemeProvider } from 'styled-components';
import { vi } from 'vitest';

import FeaturesPage from '@/editor/features/features/FeaturesPage';
import { defaultFeaturePolicies } from '@/shared/features/subscriberFeatures';

const mocks = vi.hoisted(() => ({
  load: vi.fn(),
  save: vi.fn(),
  add: vi.fn(),
  findUsers: vi.fn(),
  getUser: vi.fn(),
}));
vi.mock('@/editor/store/hooks', () => ({
  useLookup: () => [{ roles: [{ id: 'subscriber', name: 'Subscriber' }] }],
}));
vi.mock('@/editor/store/hooks/admin', () => ({
  useSettings: () => [
    {},
    { findAllSettings: mocks.load, updateSetting: mocks.save, addSetting: mocks.add },
  ],
  useUsers: () => [{}, { findUsers: mocks.findUsers, getUser: mocks.getUser }],
}));
vi.mock('@/editor/components/formik', () => ({
  FormikForm: ({ children, ...props }: any) => (
    <Formik {...props} enableReinitialize>
      {(form) => <Form>{children(form)}</Form>}
    </Formik>
  ),
}));
vi.mock('react-toastify', () => ({ toast: { success: vi.fn() } }));

const renderPage = () =>
  render(
    <ThemeProvider theme={{ css: {} }}>
      <FeaturesPage />
    </ThemeProvider>,
  );

describe('feature settings', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mocks.load.mockResolvedValue([
      {
        id: 4,
        name: 'SubscriberFeatures',
        isEnabled: true,
        version: 3,
        value: JSON.stringify(defaultFeaturePolicies()),
      },
    ]);
    mocks.save.mockImplementation(async (model) => ({ ...model, version: 4 }));
    mocks.findUsers.mockResolvedValue({
      items: [{ id: 7, username: 'alice', email: 'alice@example.com' }],
    });
  });
  it('saves enabled state and role/user grants together with the loaded version', async () => {
    renderPage();
    await waitFor(() => expect(screen.getAllByRole('checkbox')[0]).toBeEnabled());
    fireEvent.click(screen.getAllByRole('checkbox')[0]);
    fireEvent.keyDown(screen.getByRole('combobox', { name: 'Live Events roles' }), {
      key: 'ArrowDown',
    });
    fireEvent.click(await screen.findByRole('option', { name: 'Subscriber' }));
    fireEvent.keyDown(screen.getByRole('combobox', { name: 'Live Events users' }), {
      key: 'ArrowDown',
    });
    fireEvent.click(await screen.findByRole('option', { name: 'alice (alice@example.com)' }));
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(mocks.save).toHaveBeenCalledTimes(1));
    const saved = mocks.save.mock.calls[0][0];
    expect(saved.version).toBe(3);
    expect(JSON.parse(saved.value).liveEvents).toEqual({
      enabled: false,
      roles: ['subscriber'],
      userIds: [7],
    });
  });
  it('does not replace configuration when loading fails', async () => {
    mocks.load.mockRejectedValueOnce(new Error('failed'));
    renderPage();
    await screen.findByRole('alert');
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();
    expect(mocks.save).not.toHaveBeenCalled();
    expect(mocks.add).not.toHaveBeenCalled();
  });
  it('searches the server from Users and preserves selections across new and empty results', async () => {
    renderPage();
    await waitFor(() => expect(screen.getAllByRole('checkbox')[0]).toBeEnabled());
    const input = screen.getByRole('combobox', { name: 'Live Events users' });
    await waitFor(() => expect(input).toBeEnabled());
    fireEvent.change(input, { target: { value: 'alice' } });
    fireEvent.click(await screen.findByRole('option', { name: 'alice (alice@example.com)' }));
    expect(mocks.findUsers).toHaveBeenLastCalledWith(
      { keyword: 'alice', page: 1, quantity: 50 },
      true,
    );
    mocks.findUsers.mockResolvedValueOnce({ items: [] });
    fireEvent.change(input, { target: { value: 'missing' } });
    await screen.findByText('No users found.');
    expect(
      screen.queryByRole('option', { name: 'alice (alice@example.com)' }),
    ).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(mocks.save).toHaveBeenCalledTimes(1));
    expect(JSON.parse(mocks.save.mock.calls[0][0].value).liveEvents.userIds).toEqual([7]);
  });
});
