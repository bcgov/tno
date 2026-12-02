import { useFormikContext } from 'formik';
import React from 'react';

import { useDistributionListMembership } from '@/editor/features/admin/users/hooks';
import { useUsers } from '@/editor/store/hooks/admin';
import {
  CellEllipsis,
  Checkbox,
  Grid,
  SortDirection,
  type INotificationModel,
  type IUserFilter,
  type IUserModel,
} from '@/shared';

import { NotificationFilter } from './NotificationFilter';

export const NotificationSubscribersForm = () => {
  const { values, setFieldValue, isSubmitting } = useFormikContext<INotificationModel>();
  const [{ users }, { findUsers }] = useUsers();

  const [filter, setFilter] = React.useState<IUserFilter>({ page: 1, quantity: 100, sort: [] });
  const distributionLists = useDistributionListMembership(
    values.subscribers.map((s) => ({ ...s, userId: s.id })),
  );

  const fetch = React.useCallback(
    async (filter: IUserFilter) => {
      try {
        await findUsers(filter);
      } catch {}
    },
    [findUsers],
  );

  React.useEffect(() => {
    fetch(filter).catch();
    // The fetch method will result in infinite loop.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [filter]);

  return (
    <div className="subscribers-panel">
      <NotificationFilter
        notificationId={values.id}
        onSearch={async (value: string, isSubscribedToNotificationId: number | undefined) => {
          setFilter((filter) => ({
            ...filter,
            page: 1,
            keyword: value,
            isSubscribedToNotificationId,
          }));
        }}
      />
      <Grid
        items={users.items}
        pageIndex={users.page - 1}
        itemsPerPage={users.quantity}
        totalItems={users.total}
        showPaging
        onNavigatePage={async (pageIndex) => {
          setFilter((filter) => ({ ...filter, page: pageIndex + 1 }));
        }}
        onQuantityChange={async (quantity) => {
          setFilter((filter) => ({ ...filter, page: 1, quantity }));
        }}
        onSortChange={async (column, direction) => {
          setFilter((filter) => ({
            ...filter,
            page: 1,
            sort: direction === SortDirection.None ? [] : [`${column.name} ${direction}`],
          }));
        }}
        renderHeader={() => [
          { name: 'isSubscribed', label: '', size: '30px' },
          { name: 'username', label: 'Username', size: '20%', sortable: true },
          { name: 'lastName', label: 'Last Name', size: '15%', sortable: true },
          { name: 'firstName', label: 'First Name', size: '15%', sortable: true },
          { name: 'email', label: 'Email', size: 'calc(50% - 30px)', sortable: true },
        ]}
        renderColumns={(row: IUserModel) => [
          <Checkbox
            disabled={isSubmitting}
            key="1"
            name={`chk-${row.id}`}
            checked={values.subscribers.some((u) => u.id === row.id && u.isSubscribed)}
            onChange={(e) => {
              // Keep the subscription version that was loaded, a new subscriber has none.
              const subscriber = values.subscribers.find((u) => u.id === row.id);
              const user = { ...row, isSubscribed: e.target.checked, version: subscriber?.version };
              if (subscriber) {
                setFieldValue(
                  'subscribers',
                  values.subscribers.map((item) => (item.id === user.id ? user : item)),
                );
              } else setFieldValue('subscribers', [user, ...values.subscribers]);
            }}
          />,
          <>
            <CellEllipsis>{row.username}</CellEllipsis>
            {distributionLists[row.id] ? (
              <CellEllipsis className="distribution">
                Also receives via distribution list: {distributionLists[row.id].join(', ')}
              </CellEllipsis>
            ) : (
              ''
            )}
          </>,
          <CellEllipsis key="3">{row.lastName}</CellEllipsis>,
          <CellEllipsis key="4">{row.firstName}</CellEllipsis>,
          <>
            <CellEllipsis>{row.email}</CellEllipsis>
            {row.preferredEmail ? (
              <CellEllipsis className="preferred">{row.preferredEmail}</CellEllipsis>
            ) : (
              ''
            )}
          </>,
        ]}
      />
    </div>
  );
};
