import { useKeycloakWrapper } from '@/shared';
import { Button } from '@/subscriber/components/button';

import { isLocalAuthority } from './isLocalAuthority';

export interface ISignInActionsProps {
  /** Where to return after sign-in. Passed to Keycloak as given. Defaults to the current page. */
  redirectUri?: string;
}

/**
 * Provides the sign-in buttons for a page that needs the user to sign in.
 * @param param0 Component properties
 * @returns Component
 */
export const SignInActions: React.FC<ISignInActionsProps> = ({ redirectUri }) => {
  const keycloak = useKeycloakWrapper();
  const isLocal = isLocalAuthority(keycloak.instance.authServerUrl);

  const login = (idpHint?: string) => {
    keycloak.instance.login({
      idpHint,
      redirectUri: redirectUri ?? window.location.href,
      scope: 'openid',
    });
  };

  if (isLocal)
    return (
      <Button variant="primary" onClick={() => login()}>
        Sign in
      </Button>
    );

  return (
    <>
      <Button variant="primary" onClick={() => login('css-oidc')}>
        Sign in with IDIR
      </Button>
      <Button variant="secondary" onClick={() => login()}>
        Sign in with another account
      </Button>
    </>
  );
};
