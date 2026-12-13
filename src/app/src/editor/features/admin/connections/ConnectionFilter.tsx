import React from 'react';

import { ClearableFilterText } from '@/editor/components/formpage/ClearableFilterText';
import { Row } from '@/shared';

interface IAdminFilterProps {
  onFilterChange: (value: string) => void;
}

/**
 * Filter for connections.
 * @param param0 Component properties.
 * @returns Component.
 */
export const ConnectionFilter: React.FC<IAdminFilterProps> = ({ onFilterChange }) => {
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
