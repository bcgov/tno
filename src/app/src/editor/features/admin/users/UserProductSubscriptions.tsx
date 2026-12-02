import { useFormikContext } from 'formik';
import React from 'react';

import { useUsers } from '@/editor/store/hooks/admin';
import {
  Button,
  formatDate,
  Grid,
  Link,
  Show,
  type IUserModel,
  type IUserProductModel,
} from '@/shared';

import { useUserSubscriptions } from './hooks/useUserSubscriptions';

export const UserProductSubscriptions: React.FC = () => {
  const { values } = useFormikContext<IUserModel>();
  const [, { getUserProductSubscriptions }] = useUsers();

  const { subscriptions, isLoading, error, retry } = useUserSubscriptions<IUserProductModel>(
    values.id,
    values.version,
    getUserProductSubscriptions,
  );

  return (
    <div className="subscriber-list">
      <Show visible={error}>
        <div role="alert">
          Unable to load subscriptions. <Button onClick={retry}>Retry</Button>
        </div>
      </Show>
      <Grid
        isLoading={isLoading}
        items={subscriptions}
        showPaging={false}
        renderHeader={() => [
          { name: 'product.name', label: 'Name' },
          { name: 'userId', label: 'Received through' },
          { name: 'createdOn', label: 'Created', size: '120px' },
          { name: 'updatedOn', label: 'Updated', size: '120px' },
        ]}
        renderColumns={(row: IUserProductModel, rowIndex) => [
          <div key="1">
            <Link to={`/admin/products/${row.productId}`}>{row.product?.name}</Link>
          </div>,
          <div key="source">
            {row.userId === values.id ? (
              'Direct subscription'
            ) : (
              <Link to={`/admin/users/${row.userId}`}>
                Distribution list: {row.displayName || row.username}
              </Link>
            )}
          </div>,
          <div key="2">{formatDate(row.createdOn, 'YYYY-MM-DD')}</div>,
          <div key="3">{formatDate(row.updatedOn, 'YYYY-MM-DD')}</div>,
        ]}
      />
    </div>
  );
};
