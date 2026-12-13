import React from 'react';

import { ClearableFilterText } from '@/editor/components/formpage/ClearableFilterText';
import { Checkbox, Row } from '@/shared';

interface IAdminFilterProps {
  notificationId?: number;
  onFilterChange?: (value: string) => void;
  onSearch?: (value: string, isSubscribedToNotificationId: number | undefined) => void;
}

export const NotificationFilter: React.FC<IAdminFilterProps> = ({
  notificationId,
  onFilterChange,
  onSearch,
}) => {
  const [filter, setFilter] = React.useState<string>('');
  const [isSubscribedId, setIsSubscribedId] = React.useState<number>();
  return (
    <Row
      className="filter-bar field-row"
      gap="1rem"
      justifyContent={notificationId === undefined ? 'center' : undefined}
    >
      <ClearableFilterText
        onClear={() => {
          setIsSubscribedId(undefined);
          setFilter('');
          onFilterChange?.('');
          onSearch?.('', undefined);
        }}
        onChange={(e) => {
          setFilter(e.target.value);
          onFilterChange?.(e.target.value);
        }}
        onSearch={() => {
          if (onSearch) onSearch(filter, isSubscribedId);
          else onFilterChange?.(filter);
        }}
        placeholder="Search by keyword"
        name="search"
        value={filter}
      />

      {notificationId && (
        <Checkbox
          name="isSubscribed"
          label="Is subscribed"
          className="checkbox-filter"
          checked={!!isSubscribedId}
          onChange={(e) => {
            const s = e.target.checked ? notificationId : undefined;
            setIsSubscribedId(s);
            onSearch?.(filter, s);
          }}
        />
      )}
    </Row>
  );
};
