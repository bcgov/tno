import { useFormikContext } from 'formik';
import React from 'react';

import { useNotifications } from '@/editor/store/hooks/admin';
import {
  Col,
  defaultKeywordColor,
  FieldSize,
  FormikCheckbox,
  FormikText,
  FormikTextArea,
  TextArea,
  UserSearchSelect,
  type ILiveKeywordSubscriberModel,
  type INotificationModel,
} from '@/shared';

/**
 * The details of a live keyword group's notification. The group's name, description and keywords
 * are edited here and saved with the notification; the notification's name follows the group's.
 */
export const LiveNotificationDetails: React.FC = () => {
  const { values, setFieldValue } = useFormikContext<INotificationModel>();
  const [, { findLiveUsers }] = useNotifications();
  const found = React.useRef<ILiveKeywordSubscriberModel[]>([]);
  const searchUsers = React.useCallback(
    async (keyword: string) => {
      found.current = await findLiveUsers(keyword);
      return found.current;
    },
    [findLiveUsers],
  );
  const group = values.liveKeywordGroup;
  if (!group) return null;

  return (
    <Col className="form-inputs">
      <p>
        This notification belongs to a live keyword group. When a keyword is spoken during a live
        event, the group's subscribers receive one email for that event. The group's owner and
        editors also manage it on the Live Events pages.
      </p>
      <FormikText
        name="liveKeywordGroup.name"
        label="Keyword group name"
        required
        width={FieldSize.Large}
      />
      <FormikTextArea name="liveKeywordGroup.description" label="Description" />
      <TextArea
        name="liveKeywordGroup.keywords"
        label="Keywords, one per line"
        tooltip="Any one of these words or phrases matching a live transcript sends the alert."
        rows={6}
        required
        value={group.keywords.join('\n')}
        onChange={(e) => setFieldValue('liveKeywordGroup.keywords', e.target.value.split('\n'))}
      />
      <div className="frm-in live-color">
        <label htmlFor="liveKeywordGroupColor">Highlight color</label>
        <div className="live-color-value">
          <input
            id="liveKeywordGroupColor"
            type="color"
            value={group.color || defaultKeywordColor}
            onChange={(e) => setFieldValue('liveKeywordGroup.color', e.target.value)}
          />
          <span>The color the group's keywords are highlighted with in transcripts.</span>
        </div>
      </div>
      <FormikCheckbox
        label="Is Enabled"
        name="isEnabled"
        tooltip="When off, the keyword group is not matched against live transcripts and sends no alerts."
      />
      <div className="frm-in">
        <label htmlFor="liveKeywordGroupOwner">Owner</label>
        <div>
          {group.ownerName || `User ${group.ownerId}`}
          {group.ownerEmail && ` (${group.ownerEmail})`}
        </div>
        <UserSearchSelect
          name="liveKeywordGroupOwner"
          aria-label="Search users to change the owner"
          placeholder="Search users to change the owner"
          search={searchUsers}
          excludeUserIds={[group.ownerId]}
          onSelect={(option) => {
            const user = found.current.find((u) => u.userId === option.userId);
            if (!option.userId) return;
            setFieldValue('ownerId', option.userId);
            setFieldValue('liveKeywordGroup', {
              ...group,
              ownerId: option.userId,
              ownerName: user?.displayName || user?.username || option.label,
              ownerEmail: user?.email ?? option.email ?? '',
            });
          }}
        />
        <p className="owner-note">
          The new owner is subscribed to the group when it is saved. The current owner stays
          subscribed; unsubscribe them on the Subscribers tab if they should stop receiving alerts.
        </p>
      </div>
    </Col>
  );
};
