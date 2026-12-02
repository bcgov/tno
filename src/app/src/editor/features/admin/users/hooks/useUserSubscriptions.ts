import React from 'react';

/** Load a user's subscription view without retry loops or stale responses from another user. */
export const useUserSubscriptions = <T>(
  userId: number,
  version: number | undefined,
  load: (userId: number) => Promise<T[]>,
) => {
  const loadRef = React.useRef(load);
  loadRef.current = load;
  const [attempt, retry] = React.useReducer((value: number) => value + 1, 0);
  const [state, setState] = React.useState<{
    userId: number;
    version: number | undefined;
    subscriptions: T[];
    isLoading: boolean;
    error: boolean;
  }>({ userId, version, subscriptions: [], isLoading: !!userId, error: false });

  React.useEffect(() => {
    let current = true;
    setState({ userId, version, subscriptions: [], isLoading: !!userId, error: false });
    if (userId) {
      loadRef.current(userId).then(
        (subscriptions) => {
          if (current) setState({ userId, version, subscriptions, isLoading: false, error: false });
        },
        () => {
          if (current)
            setState({ userId, version, subscriptions: [], isLoading: false, error: true });
        },
      );
    }
    return () => {
      current = false;
    };
  }, [userId, version, attempt]);

  const current = state.userId === userId && state.version === version;
  return {
    subscriptions: current ? state.subscriptions : [],
    isLoading: current ? state.isLoading : !!userId,
    error: current && state.error,
    retry,
  };
};
