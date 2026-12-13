import React from 'react';

import { ClearableFilterText } from '@/editor/components/formpage/ClearableFilterText';
import { Row } from '@/shared/components/flex';

import * as styled from './styled';

export interface ISystemMessageFilterProps {
  onSearch?: (keywords: string) => void;
}

/**
 * Provides a component to filter system messages.
 * @returns Component
 */
export const SystemMessageFilter: React.FC<ISystemMessageFilterProps> = ({ onSearch }) => {
  const [filter, setFilter] = React.useState<string>('');

  return (
    <styled.SystemMessageFilter>
      <Row className="filter-bar field-row" gap="1rem" justifyContent="center">
        <ClearableFilterText
          onChange={(e) => {
            setFilter(e.target.value);
          }}
          placeholder="Search by keyword"
          name="keyword"
          value={filter}
          onSearch={() => {
            onSearch?.(filter);
          }}
          onClear={() => {
            setFilter('');
            onSearch?.('');
          }}
        />
      </Row>
    </styled.SystemMessageFilter>
  );
};
