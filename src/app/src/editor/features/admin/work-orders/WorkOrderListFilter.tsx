import React, { useState } from 'react';

import { ClearableFilterText } from '@/editor/components/formpage/ClearableFilterText';
import { useWorkOrders } from '@/editor/store/hooks/admin';
import {
  FieldSize,
  getEnumStringOptions,
  Row,
  Select,
  WorkOrderStatusName,
  WorkOrderTypeName,
} from '@/shared';

import { type IWorkOrderListFilter } from './interfaces/IWorkOrderListFilter';
import * as styled from './styled';

interface IWorkOrderFilterProps {}

/**
 * Provides a component to filter work orders.
 * @returns Component
 */
export const WorkOrderListFilter: React.FC<IWorkOrderFilterProps> = () => {
  const [{ workOrderFilter }, { storeFilter }] = useWorkOrders();
  const [filter, setFilter] = useState<IWorkOrderListFilter>(workOrderFilter);
  const statusOptions = getEnumStringOptions(WorkOrderStatusName);
  const typeOptions = getEnumStringOptions(WorkOrderTypeName);

  return (
    <styled.WorkOrderListFilter>
      <Row className="filter-bar field-row" gap="1rem" justifyContent="center">
        <Select
          name="workType"
          options={typeOptions}
          placeholder="Search by type"
          value={typeOptions.find((s) => s.value === filter.workType) || ''}
          width={FieldSize.Medium}
          clearValue=""
          onChange={(e: any) => {
            setFilter({ ...filter, workType: e.value });
          }}
        />
        <Select
          name="status"
          options={statusOptions}
          placeholder="Search by status"
          value={statusOptions.find((s) => s.value === filter.status) || ''}
          width={FieldSize.Medium}
          clearValue=""
          onChange={(e: any) => {
            setFilter({ ...filter, status: e.value ?? '' });
          }}
        />
        <ClearableFilterText
          onChange={(e) => {
            setFilter({ ...filter, keyword: e.target.value });
          }}
          placeholder="Search by keyword"
          name="keyword"
          value={filter.keyword}
          onSearch={() => {
            storeFilter(filter);
          }}
          onClear={() => {
            setFilter({
              sort: [],
              keyword: '',
              status: '',
              workType: '',
              pageIndex: 0,
              pageSize: 10,
            });
            storeFilter({
              sort: [],
              pageIndex: 0,
              pageSize: 10,
              status: '',
              workType: '',
              keyword: '',
            });
          }}
        />
      </Row>
    </styled.WorkOrderListFilter>
  );
};
