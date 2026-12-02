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
  type IUserReportModel,
} from '@/shared';

import { useUserSubscriptions } from './hooks/useUserSubscriptions';

export const UserReportSubscriptions: React.FC = () => {
  const { values } = useFormikContext<IUserModel>();
  const [, { getUserReportSubscriptions }] = useUsers();

  const { subscriptions, isLoading, error, retry } = useUserSubscriptions<IUserReportModel>(
    values.id,
    values.version,
    getUserReportSubscriptions,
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
          { name: 'report.name', label: 'Name' },
          { name: 'userId', label: 'Received through' },
          { name: 'createdOn', label: 'Created', size: '120px' },
          { name: 'updatedOn', label: 'Updated', size: '120px' },
        ]}
        renderColumns={(row: IUserReportModel, rowIndex) => [
          <div key="1">
            <Link to={`/admin/reports/${row.reportId}`}>{row.report?.name}</Link>
          </div>,
          <div key="2">
            {row.userId === values.id ? (
              'Direct subscription'
            ) : (
              <Link to={`/admin/users/${row.userId}`}>
                Distribution list: {row.displayName || row.username}
              </Link>
            )}
          </div>,
          <div key="3">{formatDate(row.createdOn, 'YYYY-MM-DD')}</div>,
          <div key="4">{formatDate(row.updatedOn, 'YYYY-MM-DD')}</div>,
        ]}
      />
    </div>
  );
};
