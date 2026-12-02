import React from 'react';

import { ClearableFilterText } from '@/editor/components/formpage/ClearableFilterText';
import { Row } from '@/shared';

interface ILLMFilterProps {
  onFilterChange: (value: string) => void;
}

export const LLMFilter: React.FC<ILLMFilterProps> = ({ onFilterChange }) => {
  const [filter, setFilter] = React.useState<string>('');
  return (
    <Row className="filter-bar field-row" gap="1rem" justifyContent="center">
      <ClearableFilterText
        onChange={(e) => {
          setFilter(e.target.value);
          onFilterChange(e.target.value);
        }}
        placeholder="Search by keyword"
        name="search"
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
