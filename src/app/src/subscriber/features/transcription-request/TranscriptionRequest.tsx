import { AxiosError } from 'axios';
import React from 'react';
import { Link, useParams, useSearchParams } from 'react-router';

import { useKeycloakWrapper } from '@/shared';
import { Button } from '@/subscriber/components/button';
import { StatusPanel } from '@/subscriber/components/status-panel';
import { SignInActions } from '@/subscriber/features/login';
import { useWorkOrders } from '@/subscriber/store/hooks';

import * as styled from './styled';
import { parseContentId, RequestState, toItemText, toRequestState } from './utils';

const pageTitle = 'Request a transcript';

/** The states after which the page offers no further request, so focus moves to the heading. */
const headingFocusStates: RequestState[] = [
  'received',
  'notAllowed',
  'notFound',
  'unavailable',
  'sessionEnded',
];

/**
 * Page where a signed-in user confirms a request for a transcript of a content item.
 * A request is sent only when the user presses the button.
 * @returns Component
 */
export const TranscriptionRequest: React.FC = () => {
  const { id } = useParams();
  const [params] = useSearchParams();
  const { authenticated } = useKeycloakWrapper();
  const [, { requestTranscript }] = useWorkOrders();

  const contentId = parseContentId(id);
  const headline = toItemText(params.get('headline'), 300);
  const source = toItemText(params.get('source'), 100);

  const [state, setState] = React.useState<RequestState>(contentId ? 'ready' : 'notFound');
  const inFlight = React.useRef(false);
  const previousState = React.useRef(state);
  const headingRef = React.useRef<HTMLHeadingElement>(null);
  const rootRef = React.useRef<HTMLDivElement>(null);

  React.useEffect(() => {
    const title = document.title;
    document.title = pageTitle;
    return () => {
      document.title = title;
    };
  }, []);

  React.useEffect(() => {
    if (previousState.current === state) return;
    previousState.current = state;
    if (headingFocusStates.includes(state)) headingRef.current?.focus();
    else if (state === 'failed') rootRef.current?.querySelector('button')?.focus();
  }, [state]);

  const handleRequest = React.useCallback(async () => {
    if (!contentId || inFlight.current) return;
    inFlight.current = true;
    setState('submitting');
    try {
      const response = await requestTranscript(contentId);
      setState(toRequestState(response?.status));
    } catch (error) {
      setState(toRequestState((error as AxiosError)?.response?.status));
    } finally {
      inFlight.current = false;
    }
  }, [contentId, requestTranscript]);

  const viewLink = <Link to={`/view/${contentId}`}>View this item</Link>;

  const renderPanel = () => {
    const panel = { headingRef, showLogo: !authenticated };
    if (state === 'notFound')
      return (
        <StatusPanel {...panel} title="Item not found" isError>
          <p>This item could not be found. It may have been removed.</p>
        </StatusPanel>
      );

    const item =
      headline || source ? (
        <dl className="item-details">
          {headline && (
            <>
              <dt>Headline</dt>
              <dd>{headline}</dd>
            </>
          )}
          {source && (
            <>
              <dt>Source</dt>
              <dd>{source}</dd>
            </>
          )}
        </dl>
      ) : (
        <p>Item details are not included in this link.</p>
      );

    if (!authenticated)
      return (
        <StatusPanel {...panel} title={pageTitle} actions={<SignInActions />}>
          {item}
          <p>
            Sign in to request a transcript of this item. You will return to this page after you
            sign in.
          </p>
        </StatusPanel>
      );

    switch (state) {
      case 'received':
        return (
          <StatusPanel {...panel} title="Transcript request received" actions={viewLink}>
            {item}
            <p>No further action is needed.</p>
          </StatusPanel>
        );
      case 'notAllowed':
        return (
          <StatusPanel {...panel} title="Request not available" isError>
            {item}
            <p>
              Your account cannot request a transcript of this item. If you think this is incorrect,
              contact your MMI administrator.
            </p>
          </StatusPanel>
        );
      case 'unavailable':
        return (
          <StatusPanel {...panel} title="Request not available" isError>
            {item}
            <p>A transcript cannot be requested for this item.</p>
          </StatusPanel>
        );
      case 'sessionEnded':
        return (
          <StatusPanel {...panel} title="Sign in again" actions={<SignInActions />}>
            {item}
            <p>Your session has ended. Sign in again to continue.</p>
          </StatusPanel>
        );
      case 'failed':
        return (
          <StatusPanel
            {...panel}
            title="Request not sent"
            isError
            actions={
              <Button variant="primary" onClick={handleRequest}>
                Try again
              </Button>
            }
          >
            {item}
            <p>Something went wrong and your request was not sent. Try again in a moment.</p>
          </StatusPanel>
        );
      default: {
        const isSubmitting = state === 'submitting';
        return (
          <StatusPanel
            {...panel}
            title={pageTitle}
            actions={
              <Button variant="primary" onClick={handleRequest} disabled={isSubmitting}>
                {isSubmitting ? 'Requesting…' : 'Request transcript'}
              </Button>
            }
          >
            {item}
            <p>
              Confirm that you would like a transcript of this item. You will receive an email when
              it is ready.
            </p>
          </StatusPanel>
        );
      }
    }
  };

  return (
    <styled.TranscriptionRequest ref={rootRef} aria-busy={state === 'submitting'}>
      {renderPanel()}
      <div role="status" className="visually-hidden">
        {state === 'submitting' ? 'Requesting transcript' : ''}
      </div>
    </styled.TranscriptionRequest>
  );
};
