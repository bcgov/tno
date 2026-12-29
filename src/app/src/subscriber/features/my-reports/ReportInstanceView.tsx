import { AxiosError } from 'axios';
import React from 'react';
import { Link } from 'react-router';

import { Col, Loading, SafeHtml, Show, useKeycloakWrapper } from '@/shared';
import { Button } from '@/subscriber/components/button';
import { StatusPanel } from '@/subscriber/components/status-panel';
import { SignInActions } from '@/subscriber/features/login';
import { useApp, useReportInstances } from '@/subscriber/store/hooks';
import { useProfileStore } from '@/subscriber/store/slices';

import * as styled from './styled';

export interface IReportInstanceViewProps {
  /** Report instance id. */
  instanceId: number;
  /** Regenerate report instance */
  regenerate?: boolean;
  /** The token of an emailed report link, sent with the request to view the instance. */
  linkToken?: string;
}

/** The answer to the last request for an instance, other than a report. */
type ViewState =
  | { kind: 'idle' }
  | { kind: 'notFound'; id: number }
  | { kind: 'denied'; id: number; status: 401 | 403 }
  | { kind: 'failed'; id: number };

interface IPanel {
  title: string;
  isError?: boolean;
  body: string;
  actions: React.ReactNode;
}

/**
 * The address to return to after sign-in: this page without its fragment, so the viewer's own
 * rights decide and a link token is not carried through sign-in.
 */
const getSignInRedirectUri = () =>
  `${window.location.origin}${window.location.pathname}${window.location.search}`;

export const ReportInstanceView: React.FC<IReportInstanceViewProps> = ({
  instanceId,
  regenerate,
  linkToken,
}) => {
  const [{ viewReportInstance }] = useReportInstances();
  const [{ requests }] = useApp();
  const [{ reportOutput }] = useProfileStore();
  const { authenticated } = useKeycloakWrapper();
  const [view, setView] = React.useState<ViewState>({ kind: 'idle' });
  const headingRef = React.useRef<HTMLHeadingElement>(null);
  // The instance whose request has not been answered yet, so the request is sent once.
  const inFlightId = React.useRef<number>(undefined);

  const output = reportOutput?.instanceId === instanceId ? reportOutput : undefined;
  const isLoading = requests.some((r) => r.group.includes('view-report'));
  const answeredId = view.kind === 'idle' ? undefined : view.id;

  const handleViewReport = React.useCallback(
    async (instanceId: number) => {
      try {
        const response = await viewReportInstance(instanceId, regenerate, {
          linkToken,
          inlineErrors: true,
        });
        // The API answers 204 (no content) for a report instance that no longer exists.
        if (!response) setView({ kind: 'notFound', id: instanceId });
      } catch (error) {
        const status = (error as AxiosError)?.response?.status;
        if (status === 401 || status === 403) setView({ kind: 'denied', id: instanceId, status });
        else setView({ kind: 'failed', id: instanceId });
      } finally {
        if (inFlightId.current === instanceId) inFlightId.current = undefined;
      }
    },
    [viewReportInstance, regenerate, linkToken],
  );

  React.useEffect(() => {
    if (
      instanceId &&
      inFlightId.current !== instanceId &&
      answeredId !== instanceId &&
      reportOutput?.instanceId !== instanceId
    ) {
      inFlightId.current = instanceId;
      handleViewReport(instanceId);
    }
    // The functions will result in infinite loop.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [instanceId, answeredId, reportOutput?.instanceId]);

  const getPanel = (): IPanel | undefined => {
    if (answeredId !== instanceId || output?.sizeError) return undefined;
    const signIn = <SignInActions redirectUri={getSignInRedirectUri()} />;
    const myReports = <Link to="/reports">Go to My Reports</Link>;
    switch (view.kind) {
      case 'notFound':
        return {
          title: 'This report is no longer available',
          isError: true,
          body: 'The report may have been removed. Recent reports are listed under My Reports.',
          actions: authenticated ? myReports : signIn,
        };
      case 'denied':
        if (authenticated && view.status === 403)
          return {
            title: 'You do not have access to this report',
            isError: true,
            body: 'This report is available to its owner and its subscribers. Ask the report owner to add you as a subscriber.',
            actions: myReports,
          };
        if (authenticated)
          return {
            title: 'Sign in again',
            isError: true,
            body: 'Your session has ended. Sign in again to view this report.',
            actions: signIn,
          };
        if (linkToken)
          return {
            title: 'This link is no longer valid',
            isError: true,
            body: 'Links in report emails stop working after a period of time. If you own this report or subscribe to it, sign in to view it.',
            actions: signIn,
          };
        return {
          title: 'Sign in to view this report',
          body: 'This link needs you to sign in. If you own this report or subscribe to it, sign in to view it.',
          actions: signIn,
        };
      case 'failed':
        return {
          title: 'Report not loaded',
          isError: true,
          body: 'Something went wrong while loading this report. Try again in a moment.',
          actions: (
            <Button variant="primary" onClick={() => setView({ kind: 'idle' })}>
              Try again
            </Button>
          ),
        };
    }
  };

  const panel = getPanel();

  // Focus moves to the heading of a status so it is read first; a shown report keeps the focus
  // where it is, so reading starts at the top of the report.
  const panelTitle = panel?.title;
  React.useEffect(() => {
    if (panelTitle) headingRef.current?.focus();
  }, [panelTitle]);

  if (output?.sizeError)
    return (
      <div role="alert">
        <strong>Report too large</strong>
        <p>{output.sizeError}</p>
      </div>
    );
  if (panel)
    return (
      <StatusPanel
        title={panel.title}
        showLogo={!authenticated}
        isError={panel.isError}
        headingRef={headingRef}
        actions={panel.actions}
      >
        <p>{panel.body}</p>
      </StatusPanel>
    );

  return (
    <styled.ReportInstanceView className="preview-section">
      <Show visible={isLoading}>
        <Loading />
      </Show>
      <div role="status" className="visually-hidden">
        {isLoading ? 'Loading report' : ''}
      </div>
      <Col className="preview-report">
        <SafeHtml className="preview-subject" html={output?.subject} profile="document" />
        {/* Rendered without ReportBody's deferred rendering, which leaves WebKit (all iOS browsers)
            unable to scroll to the report's story anchors. */}
        <SafeHtml className="preview-body" html={output?.body} profile="document" />
      </Col>
    </styled.ReportInstanceView>
  );
};
