import { fireEvent, render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { SignInActions } from '../../../features/login/SignInActions';
import { TestWrapper } from '../../utils';

const keycloak = vi.hoisted(() => ({
  instance: { authServerUrl: 'https://sso.example.com/auth', login: vi.fn() },
}));

vi.mock('@/shared', () => ({
  useKeycloakWrapper: () => keycloak,
}));

const renderActions = (component: React.ReactNode) =>
  render(<TestWrapper>{component}</TestWrapper>);

describe('SignInActions', () => {
  beforeEach(() => {
    keycloak.instance.login.mockReset();
    keycloak.instance.authServerUrl = 'https://sso.example.com/auth';
  });

  it('signs in with IDIR from the primary button', () => {
    renderActions(<SignInActions redirectUri="https://mmi.example.com/report/1" />);
    expect(screen.getAllByRole('button')).toHaveLength(2);
    fireEvent.click(screen.getByRole('button', { name: 'Sign in with IDIR' }));
    expect(keycloak.instance.login).toHaveBeenCalledTimes(1);
    expect(keycloak.instance.login).toHaveBeenCalledWith({
      idpHint: 'css-oidc',
      redirectUri: 'https://mmi.example.com/report/1',
      scope: 'openid',
    });
  });

  it('signs in with another account without a hint', () => {
    renderActions(<SignInActions redirectUri="https://mmi.example.com/report/1" />);
    fireEvent.click(screen.getByRole('button', { name: 'Sign in with another account' }));
    expect(keycloak.instance.login).toHaveBeenCalledTimes(1);
    expect(keycloak.instance.login).toHaveBeenCalledWith({
      idpHint: undefined,
      redirectUri: 'https://mmi.example.com/report/1',
      scope: 'openid',
    });
  });

  it('shows one sign-in button on a local authority', () => {
    keycloak.instance.authServerUrl = 'http://localhost:40001/';
    renderActions(<SignInActions redirectUri="https://mmi.example.com/report/1" />);
    expect(screen.getAllByRole('button')).toHaveLength(1);
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(keycloak.instance.login).toHaveBeenCalledWith({
      idpHint: undefined,
      redirectUri: 'https://mmi.example.com/report/1',
      scope: 'openid',
    });
  });

  it('returns to the current page by default', () => {
    renderActions(<SignInActions />);
    fireEvent.click(screen.getByRole('button', { name: 'Sign in with IDIR' }));
    expect(keycloak.instance.login).toHaveBeenCalledWith(
      expect.objectContaining({ redirectUri: window.location.href }),
    );
  });

  it('passes an encoded redirect URI through unchanged', () => {
    const redirectUri = 'https://mmi.example.com/transcribe/1?headline=Budget%20day#g=abc';
    renderActions(<SignInActions redirectUri={redirectUri} />);
    fireEvent.click(screen.getByRole('button', { name: 'Sign in with IDIR' }));
    expect(keycloak.instance.login).toHaveBeenCalledWith(expect.objectContaining({ redirectUri }));
  });
});
