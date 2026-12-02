import React from 'react';
import { FaPen, FaTimes, FaToggleOff, FaToggleOn, FaTrash } from 'react-icons/fa';
import { toast } from 'react-toastify';

import { useLiveEvents } from '@/editor/store/hooks';
import {
  Button,
  ButtonVariant,
  contrastTextColor,
  defaultKeywordColor,
  FieldSize,
  ILiveKeywordGroupModel,
  Modal,
  Text,
  ToggleButton,
  useLoadOnChange,
  useModal,
  UserSearchSelect,
} from '@/shared';

/** Keep Enter in these inputs from submitting the live event form around them. */
const stopEnter = (e: React.KeyboardEvent<HTMLElement>, action?: () => void) => {
  if (e.key === 'Enter') {
    e.preventDefault();
    action?.();
  }
};

interface IGroupEdit {
  id: number;
  name: string;
  keywords: string;
  color: string;
}

/**
 * Every subscriber's live keyword groups, by owner, with who receives each group's alerts.
 * Editors turn groups on or off, edit their keywords, delete them and manage their subscribers.
 * Keyword groups are not tied to one event: they are matched against every live event.
 */
export const LiveKeywordGroups: React.FC = () => {
  const api = useLiveEvents();
  const { toggle, isShowing } = useModal();
  const [groups, setGroups] = React.useState<ILiveKeywordGroupModel[]>([]);
  const [search, setSearch] = React.useState('');
  const [editing, setEditing] = React.useState<IGroupEdit>();
  const searchUsers = React.useCallback(
    async (keyword: string) => (await api.searchUsers(keyword)).data,
    [api],
  );
  const [remove, setRemove] = React.useState<ILiveKeywordGroupModel>();

  const load = React.useCallback(() => {
    api
      .findKeywordGroups()
      .then((response) => setGroups(response.data))
      .catch(() => {});
  }, [api]);

  useLoadOnChange('keyword-groups', load);

  const replace = (group: ILiveKeywordGroupModel) =>
    setGroups((current) => current.map((g) => (g.id === group.id ? group : g)));

  const update = async (group: ILiveKeywordGroupModel, message: string) => {
    try {
      const response = await api.updateKeywordGroup(group);
      replace(response.data);
      toast.success(message);
      return true;
    } catch {
      return false;
    }
  };

  const subscribe = async (
    group: ILiveKeywordGroupModel,
    change: { userId?: number; email?: string; isSubscribed: boolean },
  ) => {
    try {
      const response = await api.updateKeywordGroupSubscribers(group.id, [
        { userId: change.userId ?? 0, email: change.email, isSubscribed: change.isSubscribed },
      ]);
      replace(response.data);
    } catch {}
  };

  const filtered = React.useMemo(() => {
    const value = search.trim().toLowerCase();
    if (!value) return groups;
    return groups.filter((g) =>
      [
        g.name,
        g.ownerName,
        g.ownerEmail,
        ...g.keywords,
        ...g.subscribers.filter((s) => s.isSubscribed).flatMap((s) => [s.displayName, s.email]),
      ].some((text) => text?.toLowerCase().includes(value)),
    );
  }, [groups, search]);

  // The owners, in the order the API sorted their groups.
  const owners = React.useMemo(() => {
    const result: { ownerId: number; name: string; email: string; groups: typeof groups }[] = [];
    filtered.forEach((group) => {
      let owner = result.find((o) => o.ownerId === group.ownerId);
      if (!owner) {
        owner = {
          ownerId: group.ownerId,
          name: group.ownerName ?? '',
          email: group.ownerEmail ?? '',
          groups: [],
        };
        result.push(owner);
      }
      owner.groups.push(group);
    });
    return result;
  }, [filtered]);

  return (
    <div className="keyword-groups">
      <p>
        Subscribers create keyword groups on the Live Events page. A group is matched against every
        live event; the first match in an event emails everyone subscribed to the group once. A
        group that is off is not matched and sends no alerts.
      </p>
      <div className="filter">
        <div className="filter-name">
          <Text
            name="keywordGroupSearch"
            label="Search"
            placeholder="Owner, group, keyword or subscriber"
            width={FieldSize.Stretch}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            onKeyDown={(e) => stopEnter(e)}
          />
        </div>
      </div>
      {!owners.length && (
        <p className="empty">
          {groups.length ? 'No keyword group matches.' : 'No keyword groups.'}
        </p>
      )}
      {owners.map((owner) => (
        <section key={owner.ownerId} className="owner">
          <h3>
            {owner.name}
            {owner.email && <span className="email"> {owner.email}</span>}
            <span className="count">
              {owner.groups.length} {owner.groups.length === 1 ? 'group' : 'groups'}
            </span>
          </h3>
          {owner.groups.map((group) => {
            const subscribers = group.subscribers.filter((s) => s.isSubscribed);
            const isEditing = editing?.id === group.id;
            return (
              <div key={group.id} className={`group${group.isEnabled ? '' : ' off'}`}>
                <div className="group-header">
                  <ToggleButton
                    on={<FaToggleOn />}
                    off={<FaToggleOff />}
                    value={group.isEnabled}
                    width="25px"
                    height="25px"
                    label=""
                    className="group-toggle"
                    title={
                      group.isEnabled
                        ? 'On: matched and alerts sent. Click to turn off.'
                        : 'Off: not matched, no alerts. Click to turn on.'
                    }
                    onClick={() =>
                      update(
                        { ...group, isEnabled: !group.isEnabled },
                        `'${group.name}' is ${group.isEnabled ? 'off' : 'on'}.`,
                      )
                    }
                  />
                  {isEditing ? (
                    <Text
                      name={`group-name-${group.id}`}
                      aria-label="Group name"
                      value={editing.name}
                      onChange={(e) => setEditing({ ...editing, name: e.target.value })}
                      onKeyDown={(e) => stopEnter(e)}
                    />
                  ) : (
                    <span className="group-name">{group.name}</span>
                  )}
                  <span className="group-actions">
                    {!isEditing && (
                      <FaPen
                        className="button button-primary"
                        title="Edit"
                        aria-label={`Edit ${group.name}`}
                        onClick={() =>
                          setEditing({
                            id: group.id,
                            name: group.name,
                            keywords: group.keywords.join('\n'),
                            color: group.color || defaultKeywordColor,
                          })
                        }
                      />
                    )}
                    <FaTrash
                      className="button button-error"
                      title="Delete"
                      aria-label={`Delete ${group.name}`}
                      onClick={() => {
                        setRemove(group);
                        toggle();
                      }}
                    />
                  </span>
                </div>
                {isEditing ? (
                  <div className="group-edit">
                    <div className="color-field">
                      <label htmlFor={`group-color-${group.id}`}>Highlight color</label>
                      <input
                        id={`group-color-${group.id}`}
                        type="color"
                        value={editing.color}
                        onChange={(e) => setEditing({ ...editing, color: e.target.value })}
                      />
                    </div>
                    <label htmlFor={`group-keywords-${group.id}`}>Keywords, one per line</label>
                    <textarea
                      id={`group-keywords-${group.id}`}
                      rows={4}
                      value={editing.keywords}
                      onChange={(e) => setEditing({ ...editing, keywords: e.target.value })}
                    />
                    <div className="edit-actions">
                      <Button
                        onClick={async () => {
                          const saved = await update(
                            {
                              ...group,
                              name: editing.name.trim(),
                              color: editing.color,
                              keywords: editing.keywords
                                .split('\n')
                                .map((k) => k.trim())
                                .filter((k) => k),
                            },
                            `'${editing.name.trim()}' has been saved.`,
                          );
                          if (saved) setEditing(undefined);
                        }}
                        disabled={!editing.name.trim() || !editing.keywords.trim()}
                      >
                        Save group
                      </Button>
                      <Button
                        variant={ButtonVariant.secondary}
                        onClick={() => setEditing(undefined)}
                      >
                        Cancel
                      </Button>
                    </div>
                  </div>
                ) : (
                  <div className="keywords">
                    {group.keywords.map((k) => (
                      <span
                        key={k}
                        className="keyword"
                        style={{
                          background: group.color || defaultKeywordColor,
                          color: contrastTextColor(group.color || defaultKeywordColor),
                        }}
                      >
                        {k}
                      </span>
                    ))}
                  </div>
                )}
                <div className="subscribers">
                  <span className="label">Subscribed:</span>
                  {!subscribers.length && <span className="none">nobody</span>}
                  {subscribers.map((s) => (
                    <span key={s.userId} className="subscriber" title={s.email}>
                      {s.displayName || s.username || s.email}
                      <FaTimes
                        className="remove"
                        title="Unsubscribe"
                        aria-label={`Unsubscribe ${s.displayName || s.email}`}
                        onClick={() => subscribe(group, { userId: s.userId, isSubscribed: false })}
                      />
                    </span>
                  ))}
                  <span className="add">
                    <UserSearchSelect
                      name={`subscriber-${group.id}`}
                      aria-label={`Add a user to ${group.name}`}
                      placeholder="Search users to add"
                      search={searchUsers}
                      excludeUserIds={subscribers.map((s) => s.userId)}
                      onSelect={(option) =>
                        subscribe(group, { userId: option.userId, isSubscribed: true })
                      }
                    />
                  </span>
                </div>
              </div>
            );
          })}
        </section>
      ))}
      <Modal
        headerText="Confirm Removal"
        body={`Delete the keyword group "${remove?.name ?? ''}" owned by ${
          remove?.ownerName ?? ''
        }? Nobody will receive its alerts any more.`}
        isShowing={isShowing}
        hide={toggle}
        type="delete"
        confirmText="Yes, Remove It"
        onConfirm={async () => {
          if (!remove) return;
          try {
            await api.deleteKeywordGroup(remove);
            setGroups((current) => current.filter((g) => g.id !== remove.id));
            toast.success(`'${remove.name}' has been deleted.`);
          } catch {
          } finally {
            setRemove(undefined);
            toggle();
          }
        }}
      />
    </div>
  );
};
