import { act, fireEvent, render, screen } from '@testing-library/react';
import React from 'react';
import { MemoryRouter } from 'react-router';
import { ThemeProvider } from 'styled-components';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { ReportInstanceView } from '../../../features/my-reports/ReportInstanceView';

const state = vi.hoisted(() => ({
  output: { instanceId: 7, subject: 'First subject', body: 'First body' } as
    { instanceId: number; subject: string; body: string; sizeError?: string } | undefined,
  requests: [] as { group: string[] }[],
  view: vi.fn(),
  keycloak: {
    authenticated: false,
    instance: { authServerUrl: 'https://sso.example.com/auth', login: vi.fn() },
  },
}));
vi.mock('@/subscriber/store/hooks', () => ({
  useApp: () => [{ requests: state.requests }],
  useReportInstances: () => [{ viewReportInstance: state.view }],
}));
vi.mock('@/subscriber/store/slices', () => ({
  useProfileStore: () => [{ reportOutput: state.output }],
}));
vi.mock('../../../features/my-reports/styled', () => ({ ReportInstanceView: 'div' }));
vi.mock('@/shared', async () => ({
  SafeHtml: (
    await vi.importActual<typeof import('@/shared/components/safe-html')>(
      '@/shared/components/safe-html',
    )
  ).SafeHtml,
  Col: ({ children }: { children: React.ReactNode }) => <div>{children}</div>,
  Show: ({ visible, children }: { visible: boolean; children: React.ReactNode }) =>
    visible ? children : null,
  Loading: () => <div>Loading</div>,
  useKeycloakWrapper: () => state.keycloak,
}));
// Load only the sign-in buttons, not the whole login feature.
vi.mock('@/subscriber/features/login', async () => ({
  SignInActions: (
    await vi.importActual<typeof import('@/subscriber/features/login/SignInActions')>(
      '@/subscriber/features/login/SignInActions',
    )
  ).SignInActions,
}));

/** The notice the report engine puts in place of a chart that could not be drawn. */
const chartUnavailableNotice = `<table class="chart-unavailable" role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" style="width:100%;max-width:600px;border-collapse:separate;margin:8px 0;">
  <tr>
    <td bgcolor="#F5F5F5" align="left" style="background-color:#F5F5F5;border:1px solid #8A8A8A;border-left:4px solid #6750A4;padding:12px 16px;font-family:Arial,Helvetica,sans-serif;font-size:14px;line-height:20px;color:#1F1F1F;text-align:left;">
      <strong style="color:#1F1F1F;">Chart unavailable</strong><br>
      This chart could not be included in this report. The rest of the report is not affected.
    </td>
  </tr>
</table>`;

const view = (props: React.ComponentProps<typeof ReportInstanceView>) => (
  <ThemeProvider theme={{ css: {} }}>
    <MemoryRouter>
      <ReportInstanceView {...props} />
    </MemoryRouter>
  </ThemeProvider>
);

const statusError = (status?: number) =>
  Object.assign(new Error('Request failed'), status ? { response: { status } } : {});

const heading = () => screen.getByRole('heading', { level: 1 });

describe('Report instance navigation', () => {
  beforeEach(() => {
    state.output = { instanceId: 7, subject: 'First subject', body: 'First body' };
    state.requests = [];
    state.keycloak.authenticated = false;
    state.keycloak.instance.login.mockReset();
    state.view.mockReset().mockResolvedValue({});
  });

  it('hides the previous preview while loading another instance', async () => {
    const { rerender } = render(view({ instanceId: 7 }));
    expect(screen.getByText('First body')).toBeInTheDocument();
    rerender(view({ instanceId: 8 }));
    expect(screen.queryByText('First subject')).not.toBeInTheDocument();
    expect(screen.queryByText('First body')).not.toBeInTheDocument();
    await act(async () => {});
    expect(state.view).toHaveBeenCalledWith(8, undefined, {
      linkToken: undefined,
      inlineErrors: true,
    });
    state.output = { instanceId: 8, subject: 'Second subject', body: 'Second body' };
    rerender(view({ instanceId: 8 }));
    expect(screen.getByText('Second body')).toBeInTheDocument();
    expect(state.view).toHaveBeenCalledTimes(1);
  });

  it('shows not found without retrying a missing instance after clearing the old cache', async () => {
    state.keycloak.authenticated = true;
    state.view.mockImplementation(async () => {
      state.output = undefined;
      return undefined;
    });
    const { rerender } = await act(async () => render(view({ instanceId: 8 })));
    expect(heading()).toHaveTextContent('This report is no longer available');
    expect(screen.getByRole('link', { name: 'Go to My Reports' })).toHaveAttribute(
      'href',
      '/reports',
    );
    await act(async () => {
      rerender(view({ instanceId: 8 }));
    });
    expect(state.view).toHaveBeenCalledTimes(1);
  });
});

describe('Emailed report link states', () => {
  beforeEach(() => {
    state.output = undefined;
    state.requests = [];
    state.keycloak.authenticated = false;
    state.keycloak.instance.login.mockReset();
    state.view.mockReset();
    window.history.replaceState(null, '', '/report/instances/7/view?from=email#g=abc');
  });
  afterEach(() => window.history.replaceState(null, '', '/'));

  it('sends the link token with the view request and shows the stored report', async () => {
    state.view.mockImplementation(async () => {
      state.output = { instanceId: 7, subject: 'Daily report', body: 'Stored body' };
      return state.output;
    });
    const { rerender } = await act(async () =>
      render(view({ instanceId: 7, regenerate: false, linkToken: 'abc' })),
    );
    expect(state.view).toHaveBeenCalledTimes(1);
    expect(state.view).toHaveBeenCalledWith(7, false, { linkToken: 'abc', inlineErrors: true });
    rerender(view({ instanceId: 7, regenerate: false, linkToken: 'abc' }));
    expect(screen.getByText('Stored body')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { level: 1 })).not.toBeInTheDocument();
    expect(document.body).toHaveFocus();
  });

  it.each([
    [401, false, 'abc', 'This link is no longer valid', true],
    [403, false, 'abc', 'This link is no longer valid', true],
    [401, false, undefined, 'Sign in to view this report', true],
    [403, false, undefined, 'Sign in to view this report', true],
    [401, true, 'abc', 'Sign in again', true],
    [403, true, 'abc', 'You do not have access to this report', false],
    [403, true, undefined, 'You do not have access to this report', false],
  ])(
    'answers %s (signed in: %s, token: %s) with "%s"',
    async (status, signedIn, linkToken, title, offersSignIn) => {
      state.keycloak.authenticated = signedIn;
      state.view.mockRejectedValue(statusError(status));
      await act(async () => {
        render(view({ instanceId: 7, linkToken }));
      });
      expect(heading()).toHaveTextContent(title);
      expect(heading()).toHaveFocus();
      expect(screen.queryByText('Stored body')).not.toBeInTheDocument();
      expect(screen.queryByRole('button', { name: 'Sign in with IDIR' }) !== null).toBe(
        offersSignIn,
      );
      if (!offersSignIn)
        expect(screen.getByRole('link', { name: 'Go to My Reports' })).toBeInTheDocument();
      expect(screen.queryByRole('img', { name: 'MMI' }) !== null).toBe(!signedIn);
      expect(state.view).toHaveBeenCalledTimes(1);
    },
  );

  it('signs in to the same address without the fragment', async () => {
    state.view.mockRejectedValue(statusError(401));
    await act(async () => {
      render(view({ instanceId: 7, linkToken: 'abc' }));
    });
    fireEvent.click(screen.getByRole('button', { name: 'Sign in with IDIR' }));
    fireEvent.click(screen.getByRole('button', { name: 'Sign in with another account' }));
    const uris = state.keycloak.instance.login.mock.calls.map(([options]) => options.redirectUri);
    expect(uris).toEqual([
      `${window.location.origin}/report/instances/7/view?from=email`,
      `${window.location.origin}/report/instances/7/view?from=email`,
    ]);
    expect(JSON.stringify(state.keycloak.instance.login.mock.calls)).not.toContain('abc');
    // The address bar keeps its fragment.
    expect(window.location.hash).toBe('#g=abc');
  });

  it('shows a failed load and sends one new request when trying again', async () => {
    state.view.mockRejectedValueOnce(statusError(500)).mockRejectedValueOnce(statusError());
    await act(async () => {
      render(view({ instanceId: 7, linkToken: 'abc' }));
    });
    expect(heading()).toHaveTextContent('Report not loaded');
    expect(heading()).toHaveFocus();
    expect(screen.getByRole('alert')).toHaveTextContent('Something went wrong');
    expect(state.view).toHaveBeenCalledTimes(1);
    await act(async () => {
      fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    });
    expect(state.view).toHaveBeenCalledTimes(2);
    expect(heading()).toHaveTextContent('Report not loaded');
    expect(heading()).toHaveFocus();
  });

  it('asks a signed-out visitor to sign in when the instance no longer exists', async () => {
    state.view.mockResolvedValue(undefined);
    await act(async () => {
      render(view({ instanceId: 7, linkToken: 'abc' }));
    });
    expect(heading()).toHaveTextContent('This report is no longer available');
    expect(screen.getByRole('button', { name: 'Sign in with IDIR' })).toBeInTheDocument();
  });

  it('keeps the size feedback in place of a failed load', async () => {
    state.view.mockImplementation(async () => {
      state.output = { instanceId: 7, subject: '', body: '', sizeError: 'Too large to run.' };
      throw statusError(400);
    });
    const { rerender } = await act(async () => render(view({ instanceId: 7 })));
    rerender(view({ instanceId: 7 }));
    expect(screen.getByRole('alert')).toHaveTextContent('Too large to run.');
    expect(screen.queryByText('Report not loaded')).not.toBeInTheDocument();
  });

  it('announces loading while the request is in flight', () => {
    state.requests = [{ group: ['view-report'] }];
    state.view.mockReturnValue(new Promise(() => {}));
    render(view({ instanceId: 7, linkToken: 'abc' }));
    expect(screen.getByRole('status')).toHaveTextContent('Loading report');
  });

  it('shows the notice in place of a chart that could not be drawn', () => {
    state.output = {
      instanceId: 7,
      subject: 'Daily report',
      body: `<p>Before</p>${chartUnavailableNotice}<p>After</p>`,
    };
    render(view({ instanceId: 7 }));
    expect(screen.getByText('Chart unavailable')).toBeInTheDocument();
    expect(screen.getByText(/This chart could not be included in this report/)).toBeInTheDocument();
    expect(screen.getByText('After')).toBeInTheDocument();
  });

  it('sends one request when effects run twice in strict mode', async () => {
    state.view.mockReturnValue(new Promise(() => {}));
    await act(async () => {
      render(<React.StrictMode>{view({ instanceId: 7, linkToken: 'abc' })}</React.StrictMode>);
    });
    expect(state.view).toHaveBeenCalledTimes(1);
  });

  it('sends one new request when trying again in strict mode', async () => {
    state.view.mockRejectedValue(statusError(500));
    await act(async () => {
      render(<React.StrictMode>{view({ instanceId: 7, linkToken: 'abc' })}</React.StrictMode>);
    });
    expect(heading()).toHaveTextContent('Report not loaded');
    expect(state.view).toHaveBeenCalledTimes(1);
    await act(async () => {
      fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    });
    expect(state.view).toHaveBeenCalledTimes(2);
  });
});
