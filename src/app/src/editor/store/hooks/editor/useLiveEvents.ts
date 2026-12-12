import { AxiosResponse } from 'axios';
import React from 'react';

import { useAjaxWrapper } from '@/editor/store/hooks';
import { useApiAdminLiveSources, useApiEditorLiveEvents } from '@/shared';

type ApiRequests = Record<string, (...args: any[]) => Promise<AxiosResponse<any>>>;

/**
 * Make every request of an API hook through the app's request log, so a failure shows the
 * standard error toast (identical failures share one toast).
 * @param silent Requests that do not show the page's loading overlay, e.g. a search made while
 * typing, which would otherwise cover the form on every search.
 */
const withRequestLog = <T extends ApiRequests>(
  api: T,
  dispatch: ReturnType<typeof useAjaxWrapper>,
  prefix: string,
  silent: (keyof T)[] = [],
): T =>
  Object.fromEntries(
    Object.entries(api).map(([key, request]) => [
      key,
      (...args: any[]) =>
        dispatch(`${prefix}-${key}`, () => request(...args), undefined, silent.includes(key)),
    ]),
  ) as T;

/** The editor's live event and keyword group requests, with failures reported. */
export const useLiveEvents = () => {
  const api = useApiEditorLiveEvents();
  const dispatch = useAjaxWrapper();
  return React.useMemo(
    // Transcript catch-ups happen while an event is followed live; they must not cover the form.
    () => withRequestLog(api, dispatch, 'live-events', ['searchUsers', 'findTranscripts']),
    [api, dispatch],
  );
};

/** The administrator's live source requests, with failures reported. */
export const useLiveSources = () => {
  const api = useApiAdminLiveSources();
  const dispatch = useAjaxWrapper();
  return React.useMemo(() => withRequestLog(api, dispatch, 'live-sources'), [api, dispatch]);
};
