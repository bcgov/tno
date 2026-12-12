import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { Formik } from 'formik';
import React from 'react';
import { MemoryRouter, useLocation } from 'react-router';
import { ThemeProvider } from 'styled-components';
import { vi } from 'vitest';

import { defaultUser } from '@/editor/features/admin/users/constants/defaultUser';
import { UserNotificationSubscriptions } from '@/editor/features/admin/users/UserNotificationSubscriptions';
import { UserProductSubscriptions } from '@/editor/features/admin/users/UserProductSubscriptions';
import { UserReportSubscriptions } from '@/editor/features/admin/users/UserReportSubscriptions';

const mocks = vi.hoisted(() => ({ load: vi.fn() }));
vi.mock('@/editor/store/hooks/admin', () => ({
  useUsers: () => [
    {},
    {
      // Unstable controller references must not cause retries for an empty result.
      getUserProductSubscriptions: (id: number) => mocks.load(id),
      getUserReportSubscriptions: (id: number) => mocks.load(id),
      getUserNotificationSubscriptions: (id: number) => mocks.load(id),
    },
  ],
}));

const CurrentLocation = () => <output data-testid="location">{useLocation().pathname}</output>;

const components = {
  product: UserProductSubscriptions,
  report: UserReportSubscriptions,
  notification: UserNotificationSubscriptions,
};

describe.each(['product', 'report', 'notification'] as const)('%s subscriptions', (kind) => {
  const Component = components[kind];
  const subscription = (name: string, userId = 1) => ({
    userId,
    [`${kind}Id`]: 10,
    [kind]: { id: 10, name },
    displayName: 'Team',
    createdOn: '2026-01-01',
    updatedOn: '2026-01-02',
  });
  const view = (id: number, version = 0) => (
    <MemoryRouter>
      <CurrentLocation />
      <ThemeProvider theme={{ css: {} }}>
        <Formik
          initialValues={{ ...defaultUser, id, version }}
          onSubmit={() => {}}
          enableReinitialize
        >
          <Component />
        </Formik>
      </ThemeProvider>
    </MemoryRouter>
  );

  beforeEach(() => mocks.load.mockReset());

  it('loads another user even after a nonempty result, and ignores late responses', async () => {
    let resolveOld!: (rows: unknown[]) => void;
    mocks.load.mockResolvedValueOnce([subscription('First user')]);
    const { rerender } = render(view(1));
    await screen.findByText('First user');

    mocks.load.mockImplementationOnce(() => new Promise((resolve) => (resolveOld = resolve)));
    rerender(view(2));
    await waitFor(() => expect(mocks.load).toHaveBeenLastCalledWith(2));
    expect(screen.queryByText('First user')).not.toBeInTheDocument();

    mocks.load.mockResolvedValueOnce([subscription('Third user', 3)]);
    rerender(view(3));
    await screen.findByText('Third user');
    await act(async () => resolveOld([subscription('Late second user', 2)]));
    expect(screen.queryByText('Late second user')).not.toBeInTheDocument();
    expect(screen.getByText('Third user')).toBeInTheDocument();
  });

  it('does not refetch empty results on rerender, but refreshes after a save', async () => {
    mocks.load.mockResolvedValue([]);
    const { rerender } = render(view(1));
    await waitFor(() => expect(mocks.load).toHaveBeenCalledTimes(1));
    rerender(view(1));
    expect(mocks.load).toHaveBeenCalledTimes(1);

    mocks.load.mockResolvedValueOnce([subscription('New subscription')]);
    rerender(view(1, 1));
    await screen.findByText('New subscription');
    expect(mocks.load).toHaveBeenCalledTimes(2);
  });

  it('shows a failed load and allows an explicit retry', async () => {
    mocks.load.mockRejectedValueOnce(new Error('Failed'));
    render(view(1));
    await screen.findByRole('alert');
    expect(mocks.load).toHaveBeenCalledTimes(1);
    mocks.load.mockResolvedValueOnce([subscription('Retried')]);
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    await screen.findByText('Retried');
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('identifies direct and distribution-list delivery separately', async () => {
    mocks.load.mockResolvedValue([subscription('Direct'), subscription('Via list', 7)]);
    render(view(1));
    await screen.findByText('Direct subscription');
    fireEvent.click(screen.getByText('Distribution list: Team'));
    expect(screen.getByTestId('location')).toHaveTextContent('/admin/users/7');
  });
});
