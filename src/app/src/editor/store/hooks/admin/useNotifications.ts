import React from 'react';

import { useAjaxWrapper, useLookup } from '@/editor/store/hooks';
import { useAdminStore, type IAdminState } from '@/editor/store/slices';
import {
  useApiAdminNotifications,
  type IDashboardFilter,
  type ILiveKeywordAlertModel,
  type ILiveKeywordSubscriberModel,
  type ILiveNotificationTestModel,
  type INotificationFilter,
  type INotificationInstanceModel,
  type INotificationModel,
  type INotificationResultModel,
} from '@/shared';

interface INotificationController {
  findNotifications: (filter?: INotificationFilter) => Promise<INotificationModel[]>;
  getNotification: (id: number) => Promise<INotificationModel>;
  addNotification: (model: INotificationModel) => Promise<INotificationModel>;
  updateNotification: (model: INotificationModel) => Promise<INotificationModel>;
  deleteNotification: (model: INotificationModel) => Promise<INotificationModel>;
  previewNotification: (
    model: INotificationModel,
    contentId: number,
  ) => Promise<INotificationResultModel>;
  sendNotification: (
    model: INotificationModel,
    to: string,
    contentId?: number,
  ) => Promise<INotificationModel>;
  getDashboard: (filter: IDashboardFilter) => Promise<INotificationInstanceModel[]>;
  findLiveUsers: (keyword: string) => Promise<ILiveKeywordSubscriberModel[]>;
  findLiveAlerts: (id: number) => Promise<ILiveKeywordAlertModel[]>;
  previewLiveNotification: (
    id: number,
    model: ILiveNotificationTestModel,
  ) => Promise<INotificationResultModel>;
  sendLiveNotification: (
    id: number,
    to: string,
    model: ILiveNotificationTestModel,
  ) => Promise<INotificationModel>;
}

export const useNotifications = (): [IAdminState, INotificationController] => {
  const api = useApiAdminNotifications();
  const dispatch = useAjaxWrapper();
  const [state, store] = useAdminStore();
  const [, lookup] = useLookup();

  const controller = React.useMemo(
    () => ({
      findNotifications: async (filter?: INotificationFilter) => {
        const response = await dispatch<INotificationModel[]>(
          'find-Notifications',
          async () => await api.findNotifications(filter),
        );
        store.storeNotifications(response.data);
        return response.data;
      },
      getNotification: async (id: number) => {
        const response = await dispatch<INotificationModel>(
          'get-Notification',
          async () => await api.getNotification(id),
        );
        store.storeNotifications((Notifications) =>
          Notifications.map((ds) => {
            if (ds.id === response.data.id) return response.data;
            return ds;
          }),
        );
        return response.data;
      },
      addNotification: async (model: INotificationModel) => {
        const response = await dispatch<INotificationModel>(
          'add-Notification',
          async () => await api.addNotification(model),
        );
        store.storeNotifications((Notifications) => [...Notifications, response.data]);
        await lookup.getLookups();
        return response.data;
      },
      updateNotification: async (model: INotificationModel) => {
        const response = await dispatch<INotificationModel>(
          'update-Notification',
          async () => await api.updateNotification(model),
        );
        store.storeNotifications((Notifications) =>
          Notifications.map((ds) => {
            if (ds.id === response.data.id) return response.data;
            return ds;
          }),
        );
        await lookup.getLookups();
        return response.data;
      },
      deleteNotification: async (model: INotificationModel) => {
        const response = await dispatch<INotificationModel>(
          'delete-Notification',
          async () => await api.deleteNotification(model),
        );
        store.storeNotifications((Notifications) =>
          Notifications.filter((ds) => ds.id !== response.data.id),
        );
        await lookup.getLookups();
        return response.data;
      },
      previewNotification: async (model: INotificationModel, contentId: number) => {
        const response = await dispatch<INotificationResultModel>(
          'preview-Notification',
          async () => await api.previewNotification(model, contentId),
        );
        return response.data;
      },
      sendNotification: async (model: INotificationModel, to: string, contentId?: number) => {
        const response = await dispatch<INotificationModel>(
          'send-Notification',
          async () => await api.sendNotification(model, to, contentId),
        );
        return response.data;
      },
      findLiveUsers: async (keyword: string) => {
        const response = await dispatch<ILiveKeywordSubscriberModel[]>(
          'find-live-users',
          async () => await api.findLiveUsers(keyword),
          undefined,
          true,
        );
        return response.data;
      },
      findLiveAlerts: async (id: number) => {
        const response = await dispatch<ILiveKeywordAlertModel[]>(
          'find-live-alerts',
          async () => await api.findLiveAlerts(id),
        );
        return response.data;
      },
      previewLiveNotification: async (id: number, model: ILiveNotificationTestModel) => {
        const response = await dispatch<INotificationResultModel>(
          'preview-live-notification',
          async () => await api.previewLiveNotification(id, model),
        );
        return response.data;
      },
      sendLiveNotification: async (id: number, to: string, model: ILiveNotificationTestModel) => {
        const response = await dispatch<INotificationModel>(
          'send-live-notification',
          async () => await api.sendLiveNotification(id, to, model),
        );
        return response.data;
      },
      getDashboard: async (filter: IDashboardFilter) => {
        const response = await dispatch<INotificationInstanceModel[]>(
          'get-dashboard',
          async () => await api.getDashboard(filter),
        );
        return response.data;
      },
    }),
    [api, dispatch, lookup, store],
  );

  return [state, controller];
};
