import React from 'react';
import { Outlet, useNavigate, useParams } from 'react-router';
import { toast } from 'react-toastify';

import {
  ILiveKeywordAlertModel,
  IReportMessageModel,
  ISystemMessageModel,
  MessageTargetKey,
  ReportStatusName,
  Show,
  SummonContext,
  useKeycloakWrapper,
  useModal,
} from '@/shared';
import { BasicSearch } from '@/subscriber/components/basic-search';
import { Button } from '@/subscriber/components/button';
import { Header } from '@/subscriber/components/header';
import { Modal } from '@/subscriber/components/modal';
import { Navbar } from '@/subscriber/components/navbar';
import { navbarOptions } from '@/subscriber/components/navbar/NavbarItems';
import { FeatureAccessProvider } from '@/subscriber/features/features/FeatureAccess';
import { UnauthenticatedHome, UserInfo } from '@/subscriber/features/login';
import { useToastError } from '@/subscriber/store/hooks';
import { useApiHub } from '@/subscriber/store/hooks/signalr';

import { LayoutErrorBoundary } from '.';
import * as styled from './styled';

export interface ILayoutProps extends React.HTMLAttributes<HTMLDivElement> {
  /**
   * Whether or not the sidebar is collapsed.
   */
  collapsed?: boolean;
}

/**
 * DefaultLayout provides a div structure to organize the page for users once Keycloak has initialized.
 * @param param0 Component properties.
 * @returns DefaultLayout component.
 */
export const DefaultLayout: React.FC<ILayoutProps> = ({ children, ...rest }) => {
  const keycloak = useKeycloakWrapper();
  const { setToken } = React.useContext(SummonContext);
  const { popout } = useParams();
  const navigate = useNavigate();
  const hub = useApiHub();
  const { toggle: toggleSystemMessage, isShowing: showSystemMessage } = useModal();
  useToastError();

  const [systemMessage, setSystemMessage] = React.useState<ISystemMessageModel>();

  React.useEffect(() => {
    keycloak.instance.onTokenExpired = () => {
      keycloak.instance
        .updateToken(240)
        .then(function (refreshed: boolean) {
          if (refreshed) {
            setToken(keycloak.instance.token);
          }
        })
        .catch(function () {
          keycloak.instance.logout();
        });
    };

    return () => {
      keycloak.instance.onTokenExpired = undefined;
    };
  }, [keycloak, setToken]);

  hub.useHubEffect(MessageTargetKey.ReportStatus, async (message: IReportMessageModel) => {
    // Report has been updated, go fetch latest.
    try {
      if (message.message === 'status') {
        if (message.status === ReportStatusName.Accepted)
          toast.info(`Report "${message.subject}" has been generated and email requested.`);
        else if (message.status === ReportStatusName.Completed)
          toast.info(`Report "${message.subject}" has been sent out by email.`);
        else if (message.status === ReportStatusName.Failed)
          toast.error(`Report "${message.subject}" failed to be sent out by email.`);
      }
    } catch {}
  });

  const onSystemMessage = React.useCallback(
    (data: ISystemMessageModel) => {
      setSystemMessage(data);
      !showSystemMessage && toggleSystemMessage();
    },
    [showSystemMessage, toggleSystemMessage],
  );

  hub.useHubEffect(MessageTargetKey.SystemMessage, onSystemMessage);

  // A keyword group the user receives matched during a live event.
  const onLiveKeywordAlert = React.useCallback(
    (alert: ILiveKeywordAlertModel) => {
      if (window.location.pathname === `/live-events/${alert.liveEventId}`) return;
      toast.info(
        <div>
          <strong>{alert.liveEventName}</strong> is live: “{alert.keyword}” was mentioned (
          {alert.liveKeywordGroupName}).{' '}
          <a
            href={`/live-events/${alert.liveEventId}`}
            onClick={(e) => {
              e.preventDefault();
              navigate(`/live-events/${alert.liveEventId}`);
            }}
          >
            Listen live
          </a>
        </div>,
        { autoClose: 15000 },
      );
    },
    [navigate],
  );
  hub.useHubEffect(MessageTargetKey.LiveKeywordAlert, onLiveKeywordAlert);

  return (
    <FeatureAccessProvider>
      <styled.Layout
        className={`${!keycloak.authenticated && 'unauth'} ${!!popout && 'popout'}`}
        {...rest}
      >
        <UserInfo />
        <Show visible={keycloak.authenticated}>
          <Show visible={keycloak.hasClaim() && !popout}>
            <div className="grid-container">
              <div className="nav-bar">
                <Navbar
                  options={navbarOptions.filter(
                    (o) => !o.claims?.length || keycloak.hasClaim(o.claims),
                  )}
                />
              </div>
              <div className="search-bar">
                <BasicSearch />
              </div>
              <Header showLogo showProfile />
              <LayoutErrorBoundary>
                <main>
                  <Outlet />
                </main>
              </LayoutErrorBoundary>
            </div>
          </Show>
          <Show visible={!!popout}>
            <LayoutErrorBoundary>
              <main>
                <Outlet />
              </main>
            </LayoutErrorBoundary>
          </Show>
          <Show visible={!keycloak.hasClaim()}>
            <LayoutErrorBoundary>
              <main>
                <Outlet />
              </main>
            </LayoutErrorBoundary>
          </Show>
        </Show>
        <Show visible={!keycloak.authenticated}>
          <div className="main-window">
            <main>
              <UnauthenticatedHome />
            </main>
          </div>
        </Show>
        <Modal
          headerText={systemMessage?.name ?? 'System Message'}
          body={systemMessage?.message}
          isShowing={showSystemMessage}
          onClose={toggleSystemMessage}
          type="custom"
          customButtons={
            <Button
              variant="secondary"
              onClick={() => {
                toggleSystemMessage();
              }}
            >
              Okay
            </Button>
          }
        />
      </styled.Layout>
    </FeatureAccessProvider>
  );
};
