/**
 * Determines whether the authentication server is running locally.
 * @param authServerUrl The Keycloak authentication server URL, or the current page when it is not known.
 * @returns True when the authority host is localhost or host.docker.internal.
 */
export const isLocalAuthority = (authServerUrl?: string) => {
  const authority = authServerUrl?.replace(/\/$/, '') ?? window.location.href;
  const host = new URL(authority).host;
  return host.startsWith('localhost') || host.startsWith('host.docker.internal');
};
