import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { ThemeProvider } from 'styled-components';
import { vi } from 'vitest';

import {
  FeatureAccessProvider,
  FeatureAccessStatus,
  FeatureGate,
  useFeatureAccess,
} from '@/subscriber/features/features/FeatureAccess';

const mocks = vi.hoisted(() => ({ get: vi.fn(), userId: 1 }));
vi.mock('@/subscriber/store/slices', () => ({
  useAppStore: () => [{ userInfo: { id: mocks.userId } }],
}));
vi.mock('@/shared', () => ({
  useApi: () => ({ get: mocks.get }),
  Button: (props: any) => <button {...props} />,
  NotAuthorized: () => <div>Not authorized</div>,
}));

const Menu = () => {
  const { access } = useFeatureAccess();
  return <div>{access.liveEvents && <span>Live Events menu item</span>}</div>;
};
const view = () => (
  <ThemeProvider theme={{ css: {} }}>
    <FeatureAccessProvider>
      <Menu />
      <FeatureGate feature="liveEvents">
        <div>Live Events page</div>
      </FeatureGate>
    </FeatureAccessProvider>
  </ThemeProvider>
);

describe('subscriber feature access', () => {
  beforeEach(() => {
    mocks.get.mockReset();
    mocks.userId = 1;
  });
  it('hides both navigation and direct page access when denied', async () => {
    mocks.get.mockResolvedValue({ data: { liveEvents: false } });
    render(view());
    await screen.findByText('Not authorized');
    expect(screen.queryByText('Live Events menu item')).not.toBeInTheDocument();
    expect(screen.queryByText('Live Events page')).not.toBeInTheDocument();
  });
  it('refreshes on focus and removes access without a reload', async () => {
    mocks.get.mockResolvedValueOnce({ data: { liveEvents: true } });
    render(view());
    await screen.findByText('Live Events page');
    expect(screen.getByText('Live Events menu item')).toBeInTheDocument();
    mocks.get.mockResolvedValueOnce({ data: { liveEvents: false } });
    fireEvent(window, new Event('focus'));
    await screen.findByText('Not authorized');
  });
  it('fails closed and offers retry on network failure', async () => {
    mocks.get.mockRejectedValueOnce(new Error('offline'));
    render(view());
    await screen.findByRole('alert');
    expect(screen.queryByText('Live Events page')).not.toBeInTheDocument();
    mocks.get.mockResolvedValueOnce({ data: { liveEvents: true } });
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    await screen.findByText('Live Events page');
  });
  it('does not reuse a previous account response after impersonation changes', async () => {
    let resolveOld!: (value: unknown) => void;
    mocks.get.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveOld = resolve;
        }),
    );
    const { rerender } = render(view());
    await waitFor(() => expect(mocks.get).toHaveBeenCalledTimes(1));
    mocks.userId = 2;
    mocks.get.mockResolvedValueOnce({ data: { liveEvents: false } });
    rerender(view());
    await screen.findByText('Not authorized');
    await act(async () => resolveOld({ data: { liveEvents: true } }));
    expect(screen.queryByText('Live Events page')).not.toBeInTheDocument();
  });
  it('shows a retry on unrestricted pages when the feature endpoint is unavailable', async () => {
    mocks.get.mockRejectedValueOnce(new Error('404'));
    render(
      <FeatureAccessProvider>
        <FeatureAccessStatus />
        <Menu />
      </FeatureAccessProvider>,
    );
    await screen.findByRole('alert');
    mocks.get.mockResolvedValueOnce({ data: { liveEvents: true } });
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    await screen.findByText('Live Events menu item');
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });
});
