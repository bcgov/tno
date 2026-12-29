import { renderHook } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useApiSubscriberReportInstances } from '@/shared/hooks/api/subscriber/useApiSubscriberReportInstances';

const state = vi.hoisted(() => ({
  api: { post: vi.fn(), defaults: { baseURL: '/api' } },
  post: vi.fn(),
}));
vi.mock('axios', () => ({ default: { post: state.post } }));
vi.mock('@/shared/hooks', () => ({
  useApi: () => state.api,
  useDownload: () => vi.fn(),
}));

const url = '/subscriber/report/instances/7/view?regenerate=false';

describe('Report view request with a link token', () => {
  beforeEach(() => {
    state.api.post.mockReset().mockResolvedValue({ status: 200 });
    state.post.mockReset().mockResolvedValue({ status: 200 });
  });

  it('sends an ordinary view through the shared instance without the header', async () => {
    const { result } = renderHook(() => useApiSubscriberReportInstances());
    await result.current.viewReportInstance(7, false);
    expect(state.api.post).toHaveBeenCalledWith(url);
    expect(state.post).not.toHaveBeenCalled();
  });

  it('sends the header and no Authorization when nobody is signed in', async () => {
    const { result } = renderHook(() => useApiSubscriberReportInstances());
    await result.current.viewReportInstance(7, false, { token: 'abc' });
    expect(state.api.post).not.toHaveBeenCalled();
    expect(state.post).toHaveBeenCalledWith(url, undefined, {
      baseURL: '/api',
      headers: { 'X-Link-Grant': 'abc' },
    });
  });

  it('sends the header with the current access token of a signed-in user', async () => {
    const { result } = renderHook(() => useApiSubscriberReportInstances());
    await result.current.viewReportInstance(7, false, { token: 'abc', accessToken: 'current' });
    expect(state.post).toHaveBeenCalledWith(url, undefined, {
      baseURL: '/api',
      headers: { 'X-Link-Grant': 'abc', Authorization: 'Bearer current' },
    });
    expect(state.post.mock.calls[0][0]).not.toContain('abc');
  });
});
