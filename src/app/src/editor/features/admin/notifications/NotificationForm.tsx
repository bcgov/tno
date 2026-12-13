import 'prismjs/themes/prism.css';
import 'prismjs/components/prism-csharp';
import 'prismjs/components/prism-cshtml';
import 'prismjs/components/prism-json';

import React from 'react';
import { useLocation, useNavigate, useParams } from 'react-router';
import { toast } from 'react-toastify';

import { FormikForm } from '@/editor/components/formik';
import { useApp } from '@/editor/store/hooks';
import { useNotifications } from '@/editor/store/hooks/admin';
import {
  Button,
  ButtonVariant,
  IconButton,
  Modal,
  Row,
  Show,
  Tab,
  Tabs,
  useModal,
  type INotificationModel,
} from '@/shared';

import { defaultNotification, defaultNotificationTemplate } from './constants';
import { LiveNotificationDetails } from './LiveNotificationDetails';
import { LiveNotificationPreview } from './LiveNotificationPreview';
import { NotificationFilterForm } from './NotificationFilterForm';
import { NotificationFormDetails } from './NotificationFormDetails';
import { NotificationFormPreview } from './NotificationFormPreview';
import { NotificationFormTemplate } from './NotificationFormTemplate';
import { NotificationFormTestFilter } from './NotificationFormTestFilter';
import { NotificationSubscribersForm } from './NotificationSubscribersForm';
import * as styled from './styled';

/**
 * The page used to view and edit Notifications.
 * @returns Component.
 */
const NotificationForm: React.FC = () => {
  const navigate = useNavigate();
  const [{ userInfo }] = useApp();
  const { id } = useParams();
  const [, { getNotification, addNotification, updateNotification, deleteNotification }] =
    useNotifications();
  const { state } = useLocation();
  const { toggle, isShowing } = useModal();

  const [Notification, setNotification] = React.useState<INotificationModel>(
    state?.Notification ?? { ...defaultNotification, ownerId: userInfo?.id },
  );
  const [active, setActive] = React.useState('Notification');

  const NotificationId = Number(id);

  React.useEffect(() => {
    if (!!NotificationId && Notification?.id !== NotificationId) {
      setNotification({ ...defaultNotification, id: NotificationId }); // Do this to stop double fetch.
      getNotification(NotificationId).then((data) => {
        setNotification(data);
      });
    }
  }, [getNotification, Notification?.id, NotificationId]);

  const handleSubmit = React.useCallback(
    async (values: INotificationModel) => {
      try {
        const originalId = values.id;
        const notification: INotificationModel = values.templateId
          ? values
          : {
              ...values,
              template: {
                ...(values.template ?? defaultNotificationTemplate),
                name: `${values.name}-${Date.now().toString()}`,
              },
            };
        const result = !Notification.id
          ? await addNotification({
              ...notification,
              ownerId: notification.ownerId ?? userInfo?.id,
            })
          : await updateNotification(notification);
        setNotification(result);
        toast.success(`${result.name} has successfully been saved.`);
        if (!originalId) navigate(`/admin/Notifications/${result.id}`);
      } catch {}
    },
    [Notification.id, addNotification, navigate, updateNotification, userInfo?.id],
  );

  return (
    <styled.NotificationForm
      className={active === 'subscribers' ? 'subscribers-active' : undefined}
    >
      <FormikForm initialValues={Notification} onSubmit={handleSubmit}>
        {({ isSubmitting, values }) => {
          // A live keyword group's notification has no content filter.
          const isLive = !!values.liveKeywordGroup;
          return (
            <>
              <Row className="form-actions" gap="1rem" alignItems="center">
                {' '}
                <IconButton
                  iconType="back"
                  label="Back to Notifications"
                  className="back-button"
                  onClick={() => {
                    navigate('/admin/Notifications');
                  }}
                />
                <Row className="form-action-buttons" gap="1rem" justifyContent="flex-end">
                  <Button type="submit" disabled={isSubmitting}>
                    Save
                  </Button>
                  <Show visible={!!values.id}>
                    <Button onClick={toggle} variant={ButtonVariant.danger} disabled={isSubmitting}>
                      Delete
                    </Button>
                  </Show>
                </Row>
              </Row>
              <Tabs
                tabs={
                  <>
                    <Tab
                      label="Notification"
                      onClick={() => {
                        setActive('Notification');
                      }}
                      active={active === 'Notification'}
                    />
                    <Tab
                      label="Template"
                      onClick={() => {
                        setActive('template');
                      }}
                      active={active === 'template'}
                    />
                    {!isLive && (
                      <>
                        <Tab
                          label="Filter"
                          onClick={() => {
                            setActive('filter');
                          }}
                          active={active === 'filter'}
                        />
                        <Tab
                          label="Test Filter"
                          onClick={() => {
                            setActive('test');
                          }}
                          active={active === 'test'}
                        />
                      </>
                    )}
                    <Tab
                      label="Preview"
                      onClick={() => {
                        setActive('preview');
                      }}
                      active={active === 'preview'}
                    />
                    <Tab
                      label="Subscribers"
                      onClick={() => {
                        setActive('subscribers');
                      }}
                      active={active === 'subscribers'}
                    />
                  </>
                }
              >
                <div className="form-container">
                  <Show visible={active === 'Notification'}>
                    {isLive ? <LiveNotificationDetails /> : <NotificationFormDetails />}
                  </Show>
                  <Show visible={active === 'template'}>
                    <NotificationFormTemplate />
                  </Show>
                  <Show visible={!isLive && active === 'filter'}>
                    <NotificationFilterForm />
                  </Show>
                  <Show visible={!isLive && active === 'test'}>
                    <NotificationFormTestFilter />
                  </Show>
                  <Show visible={active === 'preview'}>
                    {isLive ? <LiveNotificationPreview /> : <NotificationFormPreview />}
                  </Show>
                  <Show visible={active === 'subscribers'}>
                    <NotificationSubscribersForm key={values.id} />
                  </Show>

                  <Modal
                    headerText="Confirm Removal"
                    body={
                      isLive
                        ? `Are you sure you wish to remove this notification? This deletes the keyword group "${values.liveKeywordGroup?.name}" and nobody will receive its alerts any more.`
                        : 'Are you sure you wish to remove this notification?'
                    }
                    isShowing={isShowing}
                    hide={toggle}
                    type="delete"
                    confirmText="Yes, Remove It"
                    onConfirm={async () => {
                      try {
                        await deleteNotification(Notification);
                        toast.success(`${Notification.name} has successfully been deleted.`);
                        navigate('/admin/notifications');
                      } finally {
                        toggle();
                      }
                    }}
                  />
                </div>
              </Tabs>
            </>
          );
        }}
      </FormikForm>
    </styled.NotificationForm>
  );
};

export default NotificationForm;
