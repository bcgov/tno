import { useFormikContext } from 'formik';

import {
  CellEllipsis,
  Checkbox,
  EmailSendToName,
  getEnumStringOptions,
  Grid,
  ProductRequestStatusName,
  ReportDistributionFormatName,
  Select,
  SortDirection,
  type IProductModel,
  type IUserFilter,
  type IUserProductModel,
  type OptionItem,
} from '@/shared';

export interface IProductReportSubscribersFormProps {
  users: IUserProductModel[];
  page: number;
  quantity: number;
  total: number;
  setFilter: React.Dispatch<React.SetStateAction<IUserFilter>>;
}

export const ProductReportSubscribersForm: React.FC<IProductReportSubscribersFormProps> = ({
  users,
  page,
  quantity,
  total,
  setFilter,
}) => {
  const { values, setFieldValue, isSubmitting } = useFormikContext<IProductModel>();
  const formatOptions = getEnumStringOptions(ReportDistributionFormatName);
  const sendToOptions = getEnumStringOptions(EmailSendToName);

  return (
    <Grid
      items={users}
      pageIndex={page - 1}
      itemsPerPage={quantity}
      totalItems={total}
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
        { name: 'format', label: 'Format', size: '15%' },
        { name: 'sendTo', label: 'Email', size: '10%' },
        { name: 'username', label: 'Username', size: '15%', sortable: true },
        { name: 'lastName', label: 'Last Name', size: 'calc(15% - 15px)', sortable: true },
        { name: 'firstName', label: 'First Name', size: 'calc(15% - 15px)', sortable: true },
        { name: 'email', label: 'Email', size: '20%', sortable: true },
      ]}
      renderColumns={(row: IUserProductModel) => {
        return [
          <Checkbox
            disabled={isSubmitting}
            key="1"
            name={`chk-${row.userId}`}
            checked={row.isSubscribed}
            onChange={(e) => {
              const subscription = {
                ...row,
                isSubscribed: e.currentTarget.checked,
                status: ProductRequestStatusName.NA,
              };
              if (values.subscribers.some((u) => u.userId === row.userId)) {
                setFieldValue(
                  'subscribers',
                  values.subscribers.map((item) =>
                    item.userId === row.userId ? subscription : item,
                  ),
                );
              } else setFieldValue('subscribers', [subscription, ...values.subscribers]);
            }}
          />,
          <Select
            isDisabled={isSubmitting}
            key="2"
            name={`subscriber-${row.userId}-format`}
            options={formatOptions}
            value={formatOptions.find((o) => o.value === row.format) ?? ''}
            onChange={(e) => {
              const option = e as OptionItem;
              const subscription = { ...row, format: option.value };
              if (values.subscribers.some((u) => u.userId === row.userId)) {
                setFieldValue(
                  'subscribers',
                  values.subscribers.map((item) =>
                    item.userId === row.userId ? subscription : item,
                  ),
                );
              } else {
                setFieldValue('subscribers', [subscription, ...values.subscribers]);
              }
            }}
            isClearable={false}
          />,
          <Select
            isDisabled={isSubmitting}
            key="3"
            name={`subscriber-${row.userId}-sendTo`}
            options={sendToOptions}
            value={sendToOptions.find((o) => o.value === row.sendTo) ?? ''}
            onChange={(e) => {
              const option = e as OptionItem;
              const subscription = { ...row, sendTo: option.value };
              if (values.subscribers.some((u) => u.userId === row.userId)) {
                setFieldValue(
                  'subscribers',
                  values.subscribers.map((item) =>
                    item.userId === row.userId ? subscription : item,
                  ),
                );
              } else {
                setFieldValue('subscribers', [subscription, ...values.subscribers]);
              }
            }}
            isClearable={false}
          />,
          <CellEllipsis key="4">{row.username}</CellEllipsis>,
          <CellEllipsis key="5">{row.lastName}</CellEllipsis>,
          <CellEllipsis key="6">{row.firstName}</CellEllipsis>,
          <>
            <CellEllipsis>{row.email}</CellEllipsis>
            {row.preferredEmail ? (
              <CellEllipsis className="preferred">{row.preferredEmail}</CellEllipsis>
            ) : (
              ''
            )}
          </>,
        ];
      }}
    />
  );
};
