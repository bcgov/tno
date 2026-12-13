import React from 'react';

import { ClearableFilterText } from '@/editor/components/formpage/ClearableFilterText';
import { Row } from '@/shared';

interface ISourceFilterProps {
  onFilterChange: (value: string) => void;
}

export const SourceFilter: React.FC<ISourceFilterProps> = ({ onFilterChange }) => {
  const [filter, setFilter] = React.useState<string>('');
  return (
    <Row className="filter field-row" gap="1rem" justifyContent="center">
      <ClearableFilterText
        name="search"
        placeholder="Search by keyword"
        onChange={(e) => {
          setFilter(e.target.value);
          onFilterChange(e.target.value);
        }}
        value={filter}
        onSearch={() => onFilterChange(filter)}
        onClear={() => {
          setFilter('');
          onFilterChange('');
        }}
      />
    </Row>
  );
};
