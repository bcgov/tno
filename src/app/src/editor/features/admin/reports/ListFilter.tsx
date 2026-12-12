import React from 'react';

import { ClearableFilterText } from '@/editor/components/formpage/ClearableFilterText';
import { useAdminStore } from '@/editor/store/slices';
import { Row } from '@/shared';

interface IAdminFilterProps {
  onFilterChange?: (value: string) => void;
  onSearch?: (value: string) => void;
}

export const ListFilter: React.FC<IAdminFilterProps> = ({ onFilterChange, onSearch }) => {
  const [{ reportFilter }, { storeReportFilter }] = useAdminStore();

  return (
    <Row className="filter-bar field-row" justifyContent="center" gap="1rem">
      <ClearableFilterText
        onChange={(e) => {
          storeReportFilter(e.target.value);
          onFilterChange?.(e.target.value);
        }}
        onSearch={() => (onSearch ?? onFilterChange)?.(reportFilter)}
        onClear={() => {
          storeReportFilter('');
          onFilterChange?.('');
          onSearch?.('');
        }}
        placeholder="Search by keyword"
        name="search"
        value={reportFilter}
      />
    </Row>
  );
};
