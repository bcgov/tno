import React from 'react';

import { ILiveKeywordGroupModel, UserSearchSelect } from '@/shared';
import { Button } from '@/subscriber/components/button';
import { useLiveEvents } from '@/subscriber/store/hooks';

export interface IKeywordGroupSubscribersProps {
  group: ILiveKeywordGroupModel;
  onChange: (
    subscribers: { userId?: number; email?: string; isSubscribed: boolean }[],
  ) => Promise<void>;
}

/**
 * Who receives the group's alerts. The owner picks colleagues (enabled subscribers), or types the
 * email of a subscriber, who is then added to their colleagues; an administrator can pick any user.
 */
export const KeywordGroupSubscribers: React.FC<IKeywordGroupSubscribersProps> = ({
  group,
  onChange,
}) => {
  const api = useLiveEvents();
  const search = React.useCallback(
    async (keyword: string) => (await api.searchUsers(keyword)).data,
    [api],
  );

  return (
    <div className="keyword-subscribers">
      <label className="field-label">Who receives the alerts</label>
      <ul>
        {group.subscribers.map((s) => (
          <li key={s.userId} className={s.isSubscribed ? '' : 'unsubscribed'}>
            <span>
              {s.displayName || s.username} <span className="email">{s.email}</span>
            </span>
            {s.userId !== group.ownerId && (
              <Button
                variant="link"
                onClick={() => onChange([{ userId: s.userId, isSubscribed: !s.isSubscribed }])}
              >
                {s.isSubscribed ? 'Remove' : 'Add back'}
              </Button>
            )}
          </li>
        ))}
      </ul>
      <UserSearchSelect
        name="subscriber"
        aria-label="Add a colleague to receive the alerts"
        placeholder="Search your colleagues, or type an email"
        search={search}
        allowEmail
        excludeUserIds={group.subscribers.filter((s) => s.isSubscribed).map((s) => s.userId)}
        onSelect={(option) =>
          onChange([
            option.userId
              ? { userId: option.userId, isSubscribed: true }
              : { email: option.email, isSubscribed: true },
          ])
        }
      />
    </div>
  );
};
