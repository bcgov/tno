import { renderHook } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useReportInstances } from '../../../store/hooks/subscriber/useReportInstances';

const state = vi.hoisted(() => ({
  api: { viewReportInstance: vi.fn() },
  store: { storeMyReports: vi.fn(), storeReportContent: vi.fn(), storeReportOutput: vi.fn() },
  dispatch: vi.fn(async (_: string, request: () => Promise<unknown>) => request()),
  keycloak: {
    authenticated: false,
    token: undefined as string | undefined,
    updateToken: vi.fn(),
    isTokenExpired: vi.fn(),
  },
}));
vi.mock('@/subscriber/store/hooks', () => ({ useAjaxWrapper: () => state.dispatch }));
vi.mock('@/subscriber/store/slices', () => ({ useProfileStore: () => [{}, state.store] }));
vi.mock('@/shared', () => ({
  useApi: () => ({ get: vi.fn() }),
  useApiSubscriberReportInstances: () => state.api,
  useKeycloakWrapper: () => ({ instance: state.keycloak }),
}));

describe('Report size feedback', () => {
  beforeEach(() => vi.clearAllMocks());

  it('replaces a stale preview with actionable size feedback for the requested instance', async () => {
    const error = {
      response: {
        data: { type: 'ReportTooLargeException', error: 'Reduce this report and refresh.' },
      },
    };
    state.api.viewReportInstance.mockRejectedValue(error);
    const { result } = renderHook(useReportInstances);
    await expect(result.current[0].viewReportInstance(31, true)).rejects.toBe(error);
    expect(state.store.storeReportOutput).toHaveBeenCalledWith({
      instanceId: 31,
      reportId: 0,
      subject: '',
      body: '',
      sizeError: 'Reduce this report and refresh.',
    });
  });

  it('does not mislabel other errors and allows a corrected report to be requested again', async () => {
    const error = { response: { data: { type: 'NotAuthorizedException', error: 'Unauthorized' } } };
    state.api.viewReportInstance.mockRejectedValueOnce(error).mockResolvedValueOnce({
      data: { reportId: 12, instanceId: 31, subject: 'Report', body: 'Reduced content' },
    });
    const { result } = renderHook(useReportInstances);
    await expect(result.current[0].viewReportInstance(31)).rejects.toBe(error);
    expect(state.store.storeReportOutput).not.toHaveBeenCalled();
    await expect(result.current[0].viewReportInstance(31, true)).resolves.toMatchObject({
      body: 'Reduced content',
    });
  });

  it.each(['success', 'size error'])(
    'ignores a late %s from another viewer after a newer preview completes',
    async (outcome) => {
      let resolveOld!: (value: unknown) => void;
      let rejectOld!: (reason: unknown) => void;
      state.api.viewReportInstance
        .mockImplementationOnce(
          () =>
            new Promise((resolve, reject) => {
              resolveOld = resolve;
              rejectOld = reject;
            }),
        )
        .mockResolvedValueOnce({ data: { reportId: 2, subject: 'New report', body: 'New body' } });
      const first = renderHook(useReportInstances);
      const second = renderHook(useReportInstances);
      const oldRequest = first.result.current[0].viewReportInstance(31).catch(() => {});
      await second.result.current[0].viewReportInstance(32);
      if (outcome === 'success') resolveOld({ data: { reportId: 1, body: 'Old body' } });
      else
        rejectOld({
          response: { data: { type: 'ReportTooLargeException', error: 'Old size error' } },
        });
      await oldRequest;
      expect(state.store.storeReportOutput).toHaveBeenCalledTimes(1);
      expect(state.store.storeReportOutput).toHaveBeenLastCalledWith({
        instanceId: 32,
        reportId: 2,
        subject: 'New report',
        body: 'New body',
      });
    },
  );
});

describe('Report view with an emailed link token', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    state.keycloak.authenticated = false;
    state.keycloak.token = undefined;
    state.keycloak.updateToken.mockResolvedValue(false);
    state.keycloak.isTokenExpired.mockReturnValue(false);
    state.api.viewReportInstance.mockResolvedValue({
      data: { reportId: 3, subject: 'Report', body: 'Stored body' },
    });
  });

  it('sends the token with no access token when nobody is signed in, and leaves errors inline', async () => {
    const { result } = renderHook(useReportInstances);
    await result.current[0].viewReportInstance(7, false, { linkToken: 'abc', inlineErrors: true });
    expect(state.api.viewReportInstance).toHaveBeenCalledWith(7, false, {
      token: 'abc',
      accessToken: undefined,
    });
    expect(state.keycloak.updateToken).not.toHaveBeenCalled();
    expect(state.dispatch).toHaveBeenCalledWith(
      'view-report-instance',
      expect.any(Function),
      'view-report',
      true,
      true,
    );
  });

  it('sends a refreshed access token when signed in', async () => {
    state.keycloak.authenticated = true;
    state.keycloak.updateToken.mockImplementation(async () => {
      state.keycloak.token = 'refreshed';
      return true;
    });
    const { result } = renderHook(useReportInstances);
    await result.current[0].viewReportInstance(7, false, { linkToken: 'abc' });
    expect(state.keycloak.updateToken).toHaveBeenCalledWith(30);
    expect(state.api.viewReportInstance).toHaveBeenCalledWith(7, false, {
      token: 'abc',
      accessToken: 'refreshed',
    });
  });

  it('sends no access token when the session cannot be refreshed', async () => {
    state.keycloak.authenticated = true;
    state.keycloak.token = 'expired';
    state.keycloak.updateToken.mockRejectedValue(new Error('Refresh failed'));
    state.keycloak.isTokenExpired.mockReturnValue(true);
    const { result } = renderHook(useReportInstances);
    await result.current[0].viewReportInstance(7, false, { linkToken: 'abc' });
    expect(state.api.viewReportInstance).toHaveBeenCalledWith(7, false, {
      token: 'abc',
      accessToken: undefined,
    });
  });

  it('keeps the token out of the store and the request log', async () => {
    const { result } = renderHook(useReportInstances);
    await result.current[0].viewReportInstance(7, false, { linkToken: 'abc', inlineErrors: true });
    expect(state.store.storeReportOutput).toHaveBeenCalledWith({
      reportId: 3,
      subject: 'Report',
      body: 'Stored body',
      instanceId: 7,
    });
    const stored = [
      ...state.store.storeReportOutput.mock.calls,
      ...state.store.storeMyReports.mock.calls,
      ...state.store.storeReportContent.mock.calls,
      ...state.dispatch.mock.calls.map((call) => call.filter((arg) => typeof arg !== 'function')),
    ];
    expect(JSON.stringify(stored)).not.toContain('abc');
  });

  it('keeps toasts for callers that pass no options', async () => {
    const { result } = renderHook(useReportInstances);
    await result.current[0].viewReportInstance(7, true);
    expect(state.api.viewReportInstance).toHaveBeenCalledWith(7, true);
    expect(state.dispatch).toHaveBeenCalledWith(
      'view-report-instance',
      expect.any(Function),
      'view-report',
      true,
      false,
    );
  });
});
