import { act, render } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { ReportView } from '../../../features/my-reports/ReportView';

const state = vi.hoisted(() => ({
  instanceView: vi.fn((_: Record<string, unknown>) => null),
  generateReport: vi.fn(),
}));
vi.mock('@/subscriber/store/hooks', () => ({
  useReports: () => [{}, { generateReport: state.generateReport }],
}));
vi.mock('../../../features/my-reports/ReportInstanceView', () => ({
  ReportInstanceView: (props: Record<string, unknown>) => state.instanceView(props),
}));

/**
 * Render the view with the router at one address and the browser at another. The two differ when
 * the sign-on check restores the fragment after the router has taken its location.
 */
const renderAt = (routerPath: string, browserPath: string = routerPath) => {
  // The view tells an instance link from a report link by the browser's address.
  window.history.replaceState(null, '', browserPath);
  return render(
    <MemoryRouter initialEntries={[routerPath]}>
      <Routes>
        <Route path="/report/instances/:id/view" element={<ReportView regenerate={false} />} />
        <Route path="/reports/:id/view" element={<ReportView />} />
      </Routes>
    </MemoryRouter>,
  );
};

describe('Emailed report link', () => {
  beforeEach(() => {
    state.instanceView.mockClear();
    state.generateReport.mockReset().mockResolvedValue({ instances: [{ id: 9 }] });
  });

  it('passes the token from the fragment to the instance view', () => {
    renderAt('/report/instances/7/view#g=abc');
    expect(state.instanceView).toHaveBeenLastCalledWith({
      instanceId: 7,
      regenerate: false,
      linkToken: 'abc',
    });
  });

  it('passes no token when the link has no fragment', () => {
    renderAt('/report/instances/7/view');
    expect(state.instanceView).toHaveBeenLastCalledWith(
      expect.objectContaining({ instanceId: 7, linkToken: undefined }),
    );
  });

  it('reads the token from the fragment only, not the query string', () => {
    renderAt('/report/instances/7/view?g=abc');
    expect(state.instanceView).toHaveBeenLastCalledWith(
      expect.objectContaining({ linkToken: undefined }),
    );
  });

  it('passes no token to a report that is generated for viewing', async () => {
    await act(async () => {
      renderAt('/reports/3/view#g=abc');
    });
    expect(state.generateReport).toHaveBeenCalledWith(3);
    expect(state.instanceView).toHaveBeenLastCalledWith(
      expect.objectContaining({ linkToken: undefined }),
    );
  });

  it("reads the token from the browser's address when the router still holds the sign-on callback", () => {
    renderAt(
      '/report/instances/7/view#error=login_required&state=x',
      '/report/instances/7/view#g=abc',
    );
    expect(state.instanceView).toHaveBeenLastCalledWith(
      expect.objectContaining({ instanceId: 7, linkToken: 'abc' }),
    );
  });

  it("passes no token when only the router's location has a fragment", () => {
    renderAt('/report/instances/7/view#g=abc', '/report/instances/7/view');
    expect(state.instanceView).toHaveBeenLastCalledWith(
      expect.objectContaining({ instanceId: 7, linkToken: undefined }),
    );
  });
});
