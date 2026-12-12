import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { Formik } from 'formik';
import React from 'react';
import { ThemeProvider } from 'styled-components';
import { vi } from 'vitest';

import { NotificationSubscribersForm } from '@/editor/features/admin/notifications/NotificationSubscribersForm';
import { ProductEveningOverviewSubscribersForm } from '@/editor/features/admin/products/ProductEveningOverviewSubscribersForm';
import { ProductReportSubscribersForm } from '@/editor/features/admin/products/ProductReportSubscribersForm';
import { ProductSubRequests } from '@/editor/features/admin/products/ProductSubRequests';
import { ReportFormSubscribers } from '@/editor/features/admin/reports/ReportFormSubscribers';
import {
  EmailSendToName,
  ProductRequestStatusName,
  ReportDistributionFormatName,
  UserAccountTypeName,
} from '@/shared';

const mocks = vi.hoisted(() => ({
  findUsers: vi.fn().mockResolvedValue(undefined),
  users: { items: [], page: 1, quantity: 100, total: 300 },
}));
vi.mock('@/editor/store/hooks/admin', () => ({
  useUsers: () => [{ users: mocks.users }, { findUsers: mocks.findUsers }],
}));
vi.mock('@/editor/features/admin/users/hooks', () => ({
  useDistributionListMembership: () => ({}),
}));
vi.mock('@/shared', async (importOriginal) => {
  const original = await importOriginal<typeof import('@/shared')>();
  return {
    ...original,
    // Exercise the forms' pagination and sort callbacks without coupling to Grid's markup.
    Grid: ({ items, renderColumns, onNavigatePage, onSortChange, onQuantityChange }: any) => (
      <div>
        <button type="button" onClick={() => onNavigatePage(1)}>
          Next page
        </button>
        <button
          type="button"
          onClick={() => onSortChange({ name: 'username' }, original.SortDirection.Ascending)}
        >
          Sort users
        </button>
        <button type="button" onClick={() => onQuantityChange(25)}>
          Page size
        </button>
        {items.map((row: any, index: number) => (
          <div key={row.userId ?? row.id}>{renderColumns(row, index)}</div>
        ))}
      </div>
    ),
    Select: ({ name, options, value, onChange, isDisabled }: any) => (
      <select
        aria-label={name}
        value={value?.value ?? ''}
        disabled={isDisabled}
        onChange={(e) => onChange(options.find((o: any) => String(o.value) === e.target.value))}
      >
        <option value="">Choose</option>
        {options.map((o: any) => (
          <option key={o.value} value={o.value}>
            {o.label}
          </option>
        ))}
      </select>
    ),
  };
});

const subscriber = {
  userId: 7,
  productId: 1,
  username: 'alice',
  email: 'alice@example.com',
  preferredEmail: '',
  firstName: 'Alice',
  lastName: 'Example',
  displayName: 'Alice',
  emailVerified: true,
  isEnabled: true,
  accountType: UserAccountTypeName.Direct,
  isSubscribed: false,
  status: ProductRequestStatusName.RequestSubscription,
  format: ReportDistributionFormatName.LinkOnly,
  sendTo: EmailSendToName.To,
};

const mount = (
  component: React.ReactNode,
  initialValues: any = { id: 1, subscribers: [] },
  submitting = false,
) => {
  let values = initialValues;
  const result = render(
    <ThemeProvider theme={{ css: {} }}>
      <Formik initialValues={initialValues} onSubmit={() => new Promise(() => {})}>
        {(form) => {
          values = form.values;
          return (
            <>
              <button onClick={() => form.setSubmitting(true)}>Start saving</button>
              {component}
            </>
          );
        }}
      </Formik>
    </ThemeProvider>,
  );
  if (submitting) fireEvent.click(screen.getByText('Start saving'));
  return { ...result, values: () => values };
};

beforeEach(() => vi.clearAllMocks());

describe.each([
  ['report', ReportFormSubscribers, 'isSubscribedToReportId'],
  ['notification', NotificationSubscribersForm, 'isSubscribedToNotificationId'],
] as const)('%s subscriber filters', (_, Component, subscriptionKey) => {
  it('retains keyword and subscription filters when paging, sorting, and resizing', async () => {
    mount(<Component />);
    fireEvent.change(screen.getByPlaceholderText('Search by keyword'), {
      target: { value: 'alice' },
    });
    fireEvent.click(screen.getByLabelText('Is subscribed'));
    await waitFor(() =>
      expect(mocks.findUsers).toHaveBeenLastCalledWith(
        expect.objectContaining({ keyword: 'alice', [subscriptionKey]: 1, page: 1 }),
      ),
    );
    fireEvent.click(screen.getByText('Next page'));
    await waitFor(() =>
      expect(mocks.findUsers).toHaveBeenLastCalledWith(
        expect.objectContaining({ keyword: 'alice', [subscriptionKey]: 1, page: 2 }),
      ),
    );
    fireEvent.click(screen.getByText('Sort users'));
    await waitFor(() =>
      expect(mocks.findUsers).toHaveBeenLastCalledWith(
        expect.objectContaining({ keyword: 'alice', [subscriptionKey]: 1, page: 1 }),
      ),
    );
    fireEvent.click(screen.getByText('Page size'));
    await waitFor(() =>
      expect(mocks.findUsers).toHaveBeenLastCalledWith(
        expect.objectContaining({ keyword: 'alice', [subscriptionKey]: 1, quantity: 25 }),
      ),
    );
  });
});

it('does not carry report A subscription filters to report B', async () => {
  const first = mount(<ReportFormSubscribers />);
  fireEvent.click(screen.getByLabelText('Is subscribed'));
  await waitFor(() =>
    expect(mocks.findUsers).toHaveBeenLastCalledWith(
      expect.objectContaining({ isSubscribedToReportId: 1 }),
    ),
  );
  first.unmount();
  mount(<ReportFormSubscribers />, { id: 2, subscribers: [] });
  expect(screen.getByLabelText('Is subscribed')).not.toBeChecked();
  fireEvent.click(screen.getByLabelText('Is subscribed'));
  await waitFor(() =>
    expect(mocks.findUsers).toHaveBeenLastCalledWith(
      expect.objectContaining({ isSubscribedToReportId: 2 }),
    ),
  );
});

describe.each([
  ['report', ProductReportSubscribersForm],
  ['overview', ProductEveningOverviewSubscribersForm],
] as const)('%s product delivery settings', (_, Component) => {
  it.each([false, true])(
    'preserves subscription state (%s) and pending requests',
    async (isSubscribed) => {
      const user = {
        ...subscriber,
        isSubscribed,
        status: isSubscribed
          ? ProductRequestStatusName.RequestUnsubscribe
          : ProductRequestStatusName.RequestSubscription,
      };
      const view = mount(
        <Component users={[user]} page={1} quantity={100} total={1} setFilter={() => {}} />,
        { id: 1, subscribers: [user] },
      );
      await act(async () =>
        fireEvent.change(screen.getByLabelText('subscriber-7-sendTo'), {
          target: { value: EmailSendToName.BCC },
        }),
      );
      expect(view.values().subscribers).toEqual([{ ...user, sendTo: EmailSendToName.BCC }]);
    },
  );

  it('disables subscription and delivery edits while saving', () => {
    const view = mount(
      <Component users={[subscriber]} page={1} quantity={100} total={1} setFilter={() => {}} />,
      { id: 1, subscribers: [subscriber] },
      true,
    );
    expect(view.container.querySelector('input[type="checkbox"]')).toBeDisabled();
    expect(screen.getByLabelText('subscriber-7-sendTo')).toBeDisabled();
  });
});

it('disables approval and rejection while saving', () => {
  mount(<ProductSubRequests />, { id: 1, subscribers: [subscriber] }, true);
  expect(screen.getByText('Approve').closest('button')).toBeDisabled();
  expect(screen.getByText('Reject').closest('button')).toBeDisabled();
});
