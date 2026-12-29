import axios, { AxiosResponse, RawAxiosRequestHeaders } from 'axios';
import React from 'react';

import {
  defaultEnvelope,
  ILifecycleToasts,
  IReportInstanceModel,
  IReportResultModel,
  useApi,
  useDownload,
} from '../..';
import { toQueryString } from '../../../utils';

/** The request header that carries the token of an emailed report link. */
export const LinkGrantHeader = 'X-Link-Grant';

/** The link token of an emailed report link, sent with the request to view the report. */
export interface IReportLinkGrantRequest {
  /** The token from the link. */
  token: string;
  /** A current access token of the signed-in user, or undefined when nobody is signed in. */
  accessToken?: string;
}

/**
 * Common hook to make requests to the API.
 * @returns CustomAxios object setup for the API.
 */
export const useApiSubscriberReportInstances = (
  options: {
    lifecycleToasts?: ILifecycleToasts;
    selector?: Function;
    envelope?: typeof defaultEnvelope;
    baseURL?: string;
  } = {},
) => {
  const api = useApi(options);
  const download = useDownload(api);

  return React.useRef({
    getReportInstance: (id: number, includeContent?: boolean, publishedOn?: Date | string) => {
      const query = { publishedOn, includeContent };
      return api.get<never, AxiosResponse<IReportInstanceModel | undefined>, any>(
        `/subscriber/report/instances/${id}?${toQueryString(query)}`,
      );
    },
    addReportInstance: (instance: IReportInstanceModel) => {
      return api.post<IReportInstanceModel, AxiosResponse<IReportInstanceModel>, any>(
        '/subscriber/report/instances',
        instance,
      );
    },
    updateReportInstance: (instance: IReportInstanceModel) => {
      return api.put<IReportInstanceModel, AxiosResponse<IReportInstanceModel>, any>(
        `/subscriber/report/instances/${instance.id}`,
        instance,
      );
    },
    deleteReportInstance: (instance: IReportInstanceModel) => {
      return api.delete<IReportInstanceModel, AxiosResponse<IReportInstanceModel>, any>(
        `/subscriber/report/instances/${instance.id}`,
        { data: instance },
      );
    },
    viewReportInstance: (
      id: number,
      regenerate: boolean = false,
      linkGrant?: IReportLinkGrantRequest,
    ) => {
      const url = `/subscriber/report/instances/${id}/view?regenerate=${regenerate}`;
      if (!linkGrant) return api.post<never, AxiosResponse<IReportResultModel>, any>(url);

      // The shared instance adds the session token to every request, including an empty or
      // expired one. This request carries only the headers named here, so the header with the
      // link token travels with this one request and a missing session sends no Authorization.
      const headers: RawAxiosRequestHeaders = { [LinkGrantHeader]: linkGrant.token };
      if (linkGrant.accessToken) headers.Authorization = `Bearer ${linkGrant.accessToken}`;
      return axios.post<never, AxiosResponse<IReportResultModel>, any>(url, undefined, {
        baseURL: api.defaults.baseURL,
        headers,
      });
    },
    exportReport: (id: number, reportName: string, groupBy?: string) => {
      return download({
        url: `/subscriber/report/instances/${id}/export?groupBy=${groupBy}`,
        method: 'get',
        fileName: `${reportName}.xlsx`,
      });
    },
    sendReportInstance: (id: number, to: string) => {
      return api.post<never, AxiosResponse<IReportInstanceModel>, any>(
        `/subscriber/report/instances/${id}/send?to=${to}`,
      );
    },
    publishReportInstance: (id: number, resend: boolean) => {
      const query = { resend };
      return api.post<never, AxiosResponse<IReportInstanceModel>, any>(
        `/subscriber/report/instances/${id}/publish?${toQueryString(query)}`,
      );
    },
  }).current;
};
