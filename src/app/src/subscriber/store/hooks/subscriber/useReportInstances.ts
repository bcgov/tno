import { AxiosError } from 'axios';
import type Keycloak from 'keycloak-js';
import React from 'react';

import {
  IReportInstanceModel,
  IReportResultModel,
  useApi,
  useApiSubscriberReportInstances,
  useKeycloakWrapper,
} from '@/shared';
import { useAjaxWrapper } from '@/subscriber/store/hooks';
import { useProfileStore } from '@/subscriber/store/slices';

import { IReportInstanceChartModel } from './interfaces';

interface IReportInstanceController {
  getReportInstance: (
    id: number,
    includeContent?: boolean,
    publishedOn?: Date | string,
  ) => Promise<IReportInstanceModel | undefined>;
  addReportInstance: (model: IReportInstanceModel) => Promise<IReportInstanceModel>;
  updateReportInstance: (model: IReportInstanceModel) => Promise<IReportInstanceModel>;
  deleteReportInstance: (model: IReportInstanceModel) => Promise<IReportInstanceModel>;
  viewReportInstance: (
    id: number,
    regenerate?: boolean,
    options?: IViewReportInstanceOptions,
  ) => Promise<IReportResultModel>;
  sendReportInstance: (id: number, to: string) => Promise<IReportInstanceModel>;
  publishReportInstance: (id: number, resend: boolean) => Promise<IReportInstanceModel>;
  exportReport: (id: number, reportName: string, groupBy?: string) => Promise<IReportInstanceModel>;
  getReportInstanceCharts: (id: number) => Promise<IReportInstanceChartModel[]>;
}

/** Options for viewing a report instance. */
export interface IViewReportInstanceOptions {
  /** The token of an emailed report link, sent with this one request. */
  linkToken?: string;
  /** Leave errors to the caller to show, instead of adding them to the error log (toast). */
  inlineErrors?: boolean;
}

/**
 * Get a current access token for the signed-in user, refreshing it when it is about to expire.
 * @param keycloak The Keycloak client.
 * @returns The access token, or undefined when nobody is signed in or the session has ended.
 */
const getCurrentAccessToken = async (keycloak: Keycloak) => {
  if (!keycloak.authenticated) return undefined;
  try {
    await keycloak.updateToken(30);
  } catch {
    // A session that cannot be refreshed is treated as signed out.
  }
  try {
    return keycloak.token && !keycloak.isTokenExpired(5) ? keycloak.token : undefined;
  } catch {
    return undefined;
  }
};

// Preview requests share one cache across viewers and refresh buttons. Only the latest
// request may publish its result, including size errors from a report left behind.
let previewRequestId = 0;

export const useReportInstances = (): [IReportInstanceController] => {
  const api = useApiSubscriberReportInstances();
  const http = React.useRef(useApi());
  const dispatch = useAjaxWrapper();
  const { instance: keycloak } = useKeycloakWrapper();
  const [, { storeMyReports, storeReportContent, storeReportOutput }] = useProfileStore();

  const controller = React.useMemo(
    () => ({
      getReportInstanceCharts: async (id: number) => {
        const response = await http.current.get<IReportInstanceChartModel[]>(
          `/subscriber/report/instances/${id}/charts`,
        );
        return response.data;
      },
      getReportInstance: async (
        id: number,
        includeContent: boolean = false,
        publishedOn?: Date | string,
      ) => {
        const response = await dispatch<IReportInstanceModel | undefined>(
          'get-report-instance',
          () => api.getReportInstance(id, includeContent, publishedOn),
        );
        if (response.status === 200 && !!response.data) {
          const instance = response.data;
          storeReportContent((reports) => {
            const result = { ...reports };
            result[instance.reportId] = instance.content.length
              ? instance.content.map((c) => c.contentId)
              : (reports[instance.reportId] ?? []);
            return result;
          });
          storeMyReports((reports) =>
            reports.map((report) => {
              const instances = report.instances.map((i) => (i.id === instance.id ? instance : i));
              if (!instances.some((i) => i.id === instance.id)) instances.unshift(instance);
              return report.id === instance.reportId ? { ...report, instances } : report;
            }),
          );
        }
        return response.data;
      },
      addReportInstance: async (model: IReportInstanceModel) => {
        const response = await dispatch<IReportInstanceModel>('add-report-instance', () =>
          api.addReportInstance(model),
        );
        if (response.status === 201 && !!response.data) {
          const instance = response.data;
          storeReportContent((reports) => {
            const result = { ...reports };
            result[instance.reportId] = instance.content.length
              ? instance.content.map((c) => c.contentId)
              : (reports[instance.reportId] ?? []);
            return result;
          });
          storeMyReports((reports) =>
            reports.map((report) =>
              report.id === instance.reportId
                ? { ...report, instances: [instance, ...report.instances] }
                : report,
            ),
          );
        }
        return response.data;
      },
      updateReportInstance: async (model: IReportInstanceModel) => {
        const response = await dispatch<IReportInstanceModel>('update-report-instance', () =>
          api.updateReportInstance(model),
        );
        if (response.status === 200 && !!response.data) {
          const instance = response.data;
          storeReportContent((reports) => {
            const result = { ...reports };
            result[instance.reportId] = instance.content.length
              ? instance.content.map((c) => c.contentId)
              : (reports[instance.reportId] ?? []);
            return result;
          });
          storeMyReports((reports) =>
            reports.map((report) => {
              const instances = report.instances.map((i) => (i.id === instance.id ? instance : i));
              if (!instances.some((i) => i.id === instance.id)) instances.unshift(instance);
              return report.id === instance.reportId ? { ...report, instances } : report;
            }),
          );
        }
        return response.data;
      },
      deleteReportInstance: async (model: IReportInstanceModel) => {
        const response = await dispatch<IReportInstanceModel>('delete-report-instance', () =>
          api.deleteReportInstance(model),
        );
        if (response.status === 200 && !!response.data) {
          const instance = response.data;
          storeReportContent((reports) => {
            const result = { ...reports };
            delete result[instance.reportId];
            return result;
          });
          storeMyReports((reports) =>
            reports.map((report) => {
              const instances = report.instances.filter((i) => i.id !== instance.id);
              return report.id === instance.reportId ? { ...report, instances } : report;
            }),
          );
        }
        return response.data;
      },
      viewReportInstance: async (
        id: number,
        regenerate: boolean = false,
        options: IViewReportInstanceOptions = {},
      ) => {
        const requestId = ++previewRequestId;
        const { linkToken, inlineErrors = false } = options;
        try {
          const response = await dispatch<IReportResultModel>(
            'view-report-instance',
            async () =>
              linkToken
                ? api.viewReportInstance(id, regenerate, {
                    token: linkToken,
                    accessToken: await getCurrentAccessToken(keycloak),
                  })
                : api.viewReportInstance(id, regenerate),
            'view-report',
            true,
            inlineErrors,
          );
          if (requestId === previewRequestId) {
            storeReportOutput(response.data ? { ...response.data, instanceId: id } : undefined);
          }
          return response.data;
        } catch (error) {
          const data = (error as AxiosError<{ type?: string; error?: string }>).response?.data;
          if (
            requestId === previewRequestId &&
            data?.type === 'ReportTooLargeException' &&
            data.error
          ) {
            // Replace any cached preview so stale HTML cannot look like a successful run.
            storeReportOutput({
              instanceId: id,
              reportId: 0,
              subject: '',
              body: '',
              sizeError: data.error,
            });
          }
          throw error;
        }
      },
      sendReportInstance: async (id: number, to: string) => {
        const response = await dispatch<IReportInstanceModel>('send-report-instance', () =>
          api.sendReportInstance(id, to),
        );
        return response.data;
      },
      publishReportInstance: async (id: number, resend: boolean) => {
        const response = await dispatch<IReportInstanceModel>('publish-report-instance', () =>
          api.publishReportInstance(id, resend),
        );
        return response.data;
      },
      exportReport: async (id: number, reportName: string, groupBy?: string) => {
        const response = await dispatch<IReportInstanceModel>('export-report', () =>
          api.exportReport(id, reportName, groupBy),
        );
        return response.data;
      },
    }),
    [api, dispatch, keycloak, storeMyReports, storeReportContent, storeReportOutput],
  );

  return [controller];
};
