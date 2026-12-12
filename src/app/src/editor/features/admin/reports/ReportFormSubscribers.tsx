import { useFormikContext } from 'formik';
import React from 'react';

import { useDistributionListMembership } from '@/editor/features/admin/users/hooks';
import { useUsers } from '@/editor/store/hooks/admin';
import {
  CellEllipsis,
  Checkbox,
  EmailSendToName,
  getEnumStringOptions,
  Grid,
  ReportDistributionFormatName,
  Select,
  SortDirection,
  type IReportModel,
  type IUserFilter,
  type IUserReportModel,
  type OptionItem,
} from '@/shared';

import { ReportSubscriberFilter } from './ReportSubscriberFilter';

/**
 * The page used to view and edit reports.
 * @returns Component.
 */
export const ReportFormSubscribers: React.FC = () => {
  const { values, setFieldValue, isSubmitting } = useFormikContext<IReportModel>();
  const [{ users }, { findUsers }] = useUsers();
  const formatOptions = getEnumStringOptions(ReportDistributionFormatName);
  const sendToOptions = getEnumStringOptions(EmailSendToName, { splitOnCapital: false });

  const [filter, setFilter] = React.useState<IUserFilter>({ page: 1, quantity: 100, sort: [] });
  const distributionLists = useDistributionListMembership(values.subscribers);

  const subscribers = users.items.map<IUserReportModel>((u) => {
    const subscriber = values.subscribers.find((s) => s.userId === u.id);
    return {
      ...u,
      userId: u.id,
      reportId: values.id,
      isSubscribed: subscriber?.isSubscribed ?? false,
      format: subscriber?.format ?? ReportDistributionFormatName.LinkOnly,
      sendTo: subscriber?.sendTo ?? EmailSendToName.To,
      status: undefined,
      // The subscription version that was loaded, or none for a new subscriber.
      version: subscriber?.version,
    };
  });
  const page = { ...users, items: subscribers };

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
      <h2>{values.name}</h2>
      <ReportSubscriberFilter
        key={values.id}
        filter={filter}
        onSearch={async (value?: IUserFilter) => {
          setFilter((filter) => ({
            ...value,
            page: 1,
            quantity: filter.quantity,
            sort: filter.sort,
          }));
        }}
      />
      <Grid
        items={page.items}
        pageIndex={page.page - 1}
        itemsPerPage={page.quantity}
        totalItems={page.total}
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
          {
            name: 'isSubscribed',
            label: '',
            size: '30px',
          },
          { name: 'username', label: 'Username', size: '160px', sortable: true },
          { name: 'lastName', label: 'Last Name', size: '140px', sortable: true },
          { name: 'firstName', label: 'First Name', size: '140px', sortable: true },
          { name: 'email', label: 'Email', sortable: true },
          { name: 'format', label: 'Format', size: '160px' },
          { name: 'sendTo', label: 'Send as', size: '120px' },
        ]}
        renderColumns={(row: IUserReportModel) => [
          <Checkbox
            disabled={isSubmitting}
            key="1"
            name={`chk-${row.userId}`}
            checked={values.subscribers.some((u) => u.userId === row.userId && u.isSubscribed)}
            onChange={(e) => {
              const user = { ...row, isSubscribed: e.target.checked };
              if (values.subscribers.some((u) => u.userId === user.userId)) {
                setFieldValue(
                  'subscribers',
                  values.subscribers.map((item) => (item.userId === user.userId ? user : item)),
                );
              } else setFieldValue('subscribers', [user, ...values.subscribers]);
            }}
          />,
          <>
            <CellEllipsis>{row.username}</CellEllipsis>
            {distributionLists[row.userId] ? (
              <CellEllipsis className="distribution">
                Also receives via distribution list: {distributionLists[row.userId].join(', ')}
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
          <Select
            isDisabled={isSubmitting}
            key="6"
            name={`subscriber-${row.userId}-format`}
            options={formatOptions}
            value={formatOptions.find((o) => o.value === row.format) ?? ''}
            onChange={(e) => {
              const option = e as OptionItem;
              if (option) {
                if (values.subscribers.some((u) => u.userId === row.userId)) {
                  const user = { ...row, format: option.value };
                  setFieldValue(
                    'subscribers',
                    values.subscribers.map((item) => (item.userId === row.userId ? user : item)),
                  );
                } else {
                  const user = {
                    ...row,
                    isSubscribed: true,
                    format: option.value,
                  };
                  setFieldValue('subscribers', [user, ...values.subscribers]);
                }
              }
            }}
            isClearable={false}
          />,
          <Select
            isDisabled={isSubmitting}
            key="7"
            name={`subscriber-${row.userId}-sendTo`}
            options={sendToOptions}
            value={sendToOptions.find((o) => o.value === row.sendTo) ?? ''}
            onChange={(e) => {
              const option = e as OptionItem;
              if (option) {
                if (values.subscribers.some((u) => u.userId === row.userId)) {
                  const user = { ...row, sendTo: option.value };
                  setFieldValue(
                    'subscribers',
                    values.subscribers.map((item) => (item.userId === row.userId ? user : item)),
                  );
                } else {
                  const user = {
                    ...row,
                    isSubscribed: true,
                    sendTo: option.value,
                  };
                  setFieldValue('subscribers', [user, ...values.subscribers]);
                }
              }
            }}
            isClearable={false}
          />,
        ]}
      />
    </div>
  );
};
