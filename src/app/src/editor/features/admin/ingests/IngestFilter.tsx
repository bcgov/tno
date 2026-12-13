import React from 'react';

import { ClearableFilterText } from '@/editor/components/formpage/ClearableFilterText';
import { useAdminStore } from '@/editor/store/slices';
import { Row } from '@/shared';

interface IIngestFilterProps {
  onFilterChange?: (value: string) => void;
}

export const IngestFilter = ({ onFilterChange }: IIngestFilterProps) => {
  const [{ ingestFilter }, { storeIngestFilter }] = useAdminStore();

  return (
    <Row className="filter-bar field-row" gap="1rem" justifyContent="center">
      <ClearableFilterText
        name="search"
        placeholder="Search by keyword"
        onChange={(e) => {
          storeIngestFilter(e.target.value);
          onFilterChange?.(e.target.value);
        }}
        value={ingestFilter}
        onSearch={() => onFilterChange?.(ingestFilter)}
        onClear={() => {
          storeIngestFilter('');
          onFilterChange?.('');
        }}
      />
    </Row>
  );
};
