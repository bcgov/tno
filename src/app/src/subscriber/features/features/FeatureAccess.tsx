import React from 'react';

import { Button, NotAuthorized, useApi } from '@/shared';
import {
  subscriberFeatures,
  type SubscriberFeatureKey,
} from '@/shared/features/subscriberFeatures';
import { useAppStore } from '@/subscriber/store/slices';

type Access = Partial<Record<SubscriberFeatureKey, boolean>>;
const FeatureContext = React.createContext<{
  access: Access;
  loading: boolean;
  error: boolean;
  refresh: () => void;
}>({ access: {}, loading: true, error: false, refresh: () => {} });

/** Refresh feature access for the current account, on focus, and every minute. */
export const FeatureAccessProvider = ({ children }: { children: React.ReactNode }) => {
  const [{ userInfo }] = useAppStore();
  const userId = userInfo?.id;
  const api = useApi();
  const apiRef = React.useRef(api);
  apiRef.current = api;
  const [attempt, refresh] = React.useReducer((value: number) => value + 1, 0);
  const [state, setState] = React.useState<{
    userId?: number;
    access: Access;
    loading: boolean;
    error: boolean;
  }>({ access: {}, loading: true, error: false });

  React.useEffect(() => {
    let current = true;
    let sequence = 0;
    setState({ userId, access: {}, loading: !!userId, error: false });
    const load = async () => {
      if (!userId) return;
      const request = ++sequence;
      try {
        const response = await apiRef.current.get('/subscriber/features');
        const access = Object.fromEntries(
          subscriberFeatures.map(({ key }) => [key, response.data?.[key] === true]),
        );
        if (current && sequence === request)
          setState({ userId, access, loading: false, error: false });
      } catch {
        if (current && sequence === request)
          setState({ userId, access: {}, loading: false, error: true });
      }
    };
    void load();
    const timer = window.setInterval(load, 60000);
    window.addEventListener('focus', load);
    return () => {
      current = false;
      window.clearInterval(timer);
      window.removeEventListener('focus', load);
    };
  }, [userId, attempt]);

  return (
    <FeatureContext.Provider
      value={{
        access: state.userId === userId ? state.access : {},
        loading: state.userId !== userId || state.loading,
        error: state.userId === userId && state.error,
        refresh,
      }}
    >
      {children}
    </FeatureContext.Provider>
  );
};

export const useFeatureAccess = () => React.useContext(FeatureContext);

export const FeatureGate = ({
  feature,
  children,
}: {
  feature: SubscriberFeatureKey;
  children: React.ReactNode;
}) => {
  const { access, loading, error, refresh } = useFeatureAccess();
  if (loading) return <div role="status">Loading feature access…</div>;
  if (error)
    return (
      <div role="alert">
        Unable to load feature access. <Button onClick={refresh}>Retry</Button>
      </div>
    );
  if (!access[feature]) return <NotAuthorized />;
  return <>{children}</>;
};

/** Report failed access loading even when the user is on an unrestricted page. */
export const FeatureAccessStatus = () => {
  const { error, refresh } = useFeatureAccess();
  if (!error) return null;
  return (
    <div role="alert">
      Unable to load features. <Button onClick={refresh}>Retry</Button>
    </div>
  );
};
