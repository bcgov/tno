import React from 'react';
import { FaEdit, FaPlus, FaToggleOff, FaToggleOn, FaTrash } from 'react-icons/fa';
import { toast } from 'react-toastify';

import {
  contrastTextColor,
  defaultKeywordColor,
  ILiveKeywordGroupModel,
  ILiveKeywordSubscriberModel,
  ToggleButton,
  useModal,
} from '@/shared';
import { Action } from '@/subscriber/components/action';
import { Button } from '@/subscriber/components/button';
import { Modal } from '@/subscriber/components/modal';
import { useLiveEvents } from '@/subscriber/store/hooks';

import { defaultKeywordGroup } from '../constants';
import { KeywordGroupForm } from './KeywordGroupForm';
import { KeywordGroupSubscribers } from './KeywordGroupSubscribers';

export interface IKeywordGroupsProps {
  userId: number;
  groups: ILiveKeywordGroupModel[];
  onChange: (groups: ILiveKeywordGroupModel[]) => void;
  /** The ids of the groups that alerted during the event being viewed. */
  alertedGroupIds?: number[];
}

/**
 * The user's keyword groups: what is highlighted in transcripts and what sends alerts.
 * Owners edit their groups and choose who receives them; subscribers can unsubscribe.
 */
export const KeywordGroups: React.FC<IKeywordGroupsProps> = ({
  userId,
  groups,
  onChange,
  alertedGroupIds = [],
}) => {
  const api = useLiveEvents();
  const { isShowing, toggle } = useModal();
  const [editing, setEditing] = React.useState<ILiveKeywordGroupModel>();
  const [deleting, setDeleting] = React.useState<ILiveKeywordGroupModel>();

  const replace = (group: ILiveKeywordGroupModel) =>
    onChange(
      groups.some((g) => g.id === group.id)
        ? groups.map((g) => (g.id === group.id ? group : g))
        : [...groups, group],
    );

  const handleSave = async (group: ILiveKeywordGroupModel) => {
    try {
      const response = group.id
        ? await api.updateKeywordGroup(group)
        : await api.addKeywordGroup(group);
      replace(response.data);
      setEditing(undefined);
      toast.success(`Saved keyword group '${response.data.name}'.`);
    } catch {}
  };

  const handleToggle = async (group: ILiveKeywordGroupModel) => {
    try {
      const response = await api.updateKeywordGroup({ ...group, isEnabled: !group.isEnabled });
      replace(response.data);
      toast.success(
        `'${response.data.name}' is ${response.data.isEnabled ? 'on' : 'off'}${
          response.data.isEnabled ? '' : ', it will not send alerts'
        }.`,
      );
    } catch {}
  };

  const handleSubscribers = async (
    group: ILiveKeywordGroupModel,
    changes: { userId?: number; email?: string; isSubscribed: boolean }[],
  ) => {
    try {
      const response = await api.updateKeywordGroupSubscribers(
        group.id,
        changes.map(
          (c) =>
            ({
              userId: c.userId ?? 0,
              email: c.email,
              isSubscribed: c.isSubscribed,
            }) as ILiveKeywordSubscriberModel,
        ),
      );
      replace(response.data);
      setEditing((current) => (current?.id === group.id ? response.data : current));
    } catch {}
  };

  const handleDelete = async (group: ILiveKeywordGroupModel) => {
    try {
      if (group.ownerId === userId) await api.deleteKeywordGroup(group);
      else await api.unsubscribeKeywordGroup(group.id);
      onChange(groups.filter((g) => g.id !== group.id));
      toast.success(
        group.ownerId === userId
          ? `Deleted keyword group '${group.name}'.`
          : `You no longer receive alerts for '${group.name}'.`,
      );
    } catch {}
  };

  return (
    <div className="keyword-groups">
      <div className="panel-header">
        <h2>My keywords</h2>
        {!editing && (
          <Button variant="secondary" onClick={() => setEditing({ ...defaultKeywordGroup })}>
            <FaPlus /> New group
          </Button>
        )}
      </div>
      <p className="hint">
        The first time a group's keyword is said during an event, everyone who receives the group is
        emailed once with the transcript and a link to listen live.
      </p>
      {editing && (
        <div className="keyword-edit">
          <KeywordGroupForm
            group={editing}
            onSave={handleSave}
            onCancel={() => setEditing(undefined)}
          />
          {!!editing.id && (
            <KeywordGroupSubscribers
              group={editing}
              onChange={(changes) => handleSubscribers(editing, changes)}
            />
          )}
        </div>
      )}
      {!editing && !groups.length && (
        <div className="empty">Add a group of keywords to be alerted when they are mentioned.</div>
      )}
      {!editing &&
        groups.map((group) => {
          const owned = group.ownerId === userId;
          const alerted = alertedGroupIds.includes(group.id);
          return (
            <div key={group.id} className={`keyword-group${group.isEnabled ? '' : ' disabled'}`}>
              <div className="group-header">
                <span className="group-name">{group.name}</span>
                {alerted && <span className="badge alerted">Alert sent</span>}
                {!owned && !group.isEnabled && <span className="badge">Off</span>}
                <span className="group-actions">
                  {owned && (
                    <ToggleButton
                      on={<FaToggleOn />}
                      off={<FaToggleOff />}
                      value={group.isEnabled}
                      width="2rem"
                      height="2rem"
                      label=""
                      className="group-toggle"
                      title={
                        group.isEnabled
                          ? 'On: matched and alerts sent. Click to turn off.'
                          : 'Off: not matched, no alerts. Click to turn on.'
                      }
                      onClick={() => handleToggle(group)}
                    />
                  )}
                  {owned && (
                    <Action
                      icon={<FaEdit />}
                      size="1.25rem"
                      title="Edit"
                      onClick={() => setEditing(group)}
                    />
                  )}
                  <Action
                    icon={<FaTrash />}
                    size="1.25rem"
                    title={owned ? 'Delete' : 'Unsubscribe'}
                    onClick={() => {
                      setDeleting(group);
                      toggle();
                    }}
                  />
                </span>
              </div>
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
              <div className="group-meta">
                {owned
                  ? `${group.subscribers.filter((s) => s.isSubscribed).length} receiving alerts`
                  : `Shared by ${group.ownerName}`}
              </div>
            </div>
          );
        })}
      <Modal
        headerText={deleting?.ownerId === userId ? 'Delete keyword group' : 'Unsubscribe'}
        body={
          deleting?.ownerId === userId
            ? `Delete '${deleting?.name}'? Nobody will receive its alerts any more.`
            : `Stop receiving alerts for '${deleting?.name}'?`
        }
        isShowing={isShowing}
        onClose={toggle}
        type="delete"
        confirmText={deleting?.ownerId === userId ? 'Yes, delete it' : 'Yes, unsubscribe'}
        onConfirm={() => {
          if (deleting) handleDelete(deleting);
          toggle();
        }}
      />
    </div>
  );
};
