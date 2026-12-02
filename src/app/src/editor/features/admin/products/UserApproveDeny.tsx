import { useFormikContext } from 'formik';
import React from 'react';

import { Row, ToggleGroup, type IUserProductModel } from '@/shared';

export interface IUserApproveDenyProps {
  user: IUserProductModel;
  onChange: (approve: boolean) => void;
}

export const UserApproveDeny: React.FC<IUserApproveDenyProps> = ({ user, onChange }) => {
  const { isSubmitting } = useFormikContext();

  return (
    <Row className="user-row">
      <div className="user-name">{`${user.email} `}</div>
      <ToggleGroup
        disabled={isSubmitting}
        options={[
          {
            label: 'Approve',
            onClick: () => {
              onChange(true);
            },
          },
          {
            label: 'Reject',
            onClick: () => {
              onChange(false);
            },
          },
        ]}
        className="toggle-group"
      />
    </Row>
  );
};
