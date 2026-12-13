import { useFormikContext } from 'formik';
import React from 'react';

import { ClearableFilterText } from '@/editor/components/formpage/ClearableFilterText';
import { Checkbox, Row, type IReportModel, type IUserFilter } from '@/shared';

interface IAdminFilterProps {
  filter: IUserFilter;
  onFilterChange?: (value: IUserFilter) => void;
  onSearch?: (value?: IUserFilter) => void;
}

export const ReportSubscriberFilter: React.FC<IAdminFilterProps> = ({
  filter,
  onFilterChange,
  onSearch,
}) => {
  const { values } = useFormikContext<IReportModel>();
  const [keyword, setKeyword] = React.useState(filter.keyword ?? '');
  const reportSubscriberFilter = { ...filter, keyword };

  return (
    <Row className="filter-bar field-row" gap="1rem">
      <ClearableFilterText
        onClear={() => {
          setKeyword('');
          onFilterChange?.({});
          onSearch?.();
        }}
        onChange={(e) => {
          const filter = { ...reportSubscriberFilter, keyword: e.target.value };
          setKeyword(filter.keyword ?? '');
          onFilterChange?.(filter);
        }}
        onSearch={() => {
          onSearch?.(reportSubscriberFilter);
        }}
        placeholder="Search by keyword"
        name="search"
        value={reportSubscriberFilter.keyword}
      />
      <Checkbox
        name="isSubscribed"
        label="Is subscribed"
        checked={!!reportSubscriberFilter.isSubscribedToReportId}
        onChange={(e) => {
          const filter = {
            ...reportSubscriberFilter,
            isSubscribedToReportId: e.target.checked ? values.id : undefined,
          };
          setKeyword(filter.keyword ?? '');
          onFilterChange?.(filter);
          onSearch?.(filter);
        }}
      />
    </Row>
  );
};
