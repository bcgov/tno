import React from 'react';

import { ClearableFilterText } from '@/editor/components/formpage/ClearableFilterText';
import { Checkbox, Row, Show, type IUserFilter } from '@/shared';

interface IAdminFilterProps {
  productId?: number;
  filter: IUserFilter;
  onChange?: (filter: IUserFilter) => void;
  onSearch?: (filter: IUserFilter) => void;
}

export const ProductFilter: React.FC<IAdminFilterProps> = ({
  productId,
  filter,
  onChange,
  onSearch,
}) => {
  const [keywords, setKeywords] = React.useState('');

  return (
    <Row
      className="filter-bar field-row"
      gap="1rem"
      justifyContent={productId === undefined ? 'center' : undefined}
    >
      <Show visible={productId !== undefined}>
        <Checkbox
          name="isSubscribed"
          label="Is subscribed"
          className="checkbox-filter"
          checked={!!filter?.isSubscribedToProductId}
          onChange={(e) => {
            onSearch?.({
              ...filter,
              isSubscribedToProductId: e.target.checked ? productId : undefined,
            });
          }}
        />
      </Show>
      <ClearableFilterText
        onClear={() => {
          setKeywords('');
          onSearch?.({ ...filter, keyword: '', isSubscribedToProductId: undefined });
        }}
        onChange={(e) => {
          setKeywords(e.target.value);
          onChange?.({ ...filter, keyword: keywords });
        }}
        onSearch={() => {
          onSearch?.({ ...filter, keyword: keywords });
        }}
        placeholder="Search by keyword"
        name="search"
        value={keywords}
      />
    </Row>
  );
};
