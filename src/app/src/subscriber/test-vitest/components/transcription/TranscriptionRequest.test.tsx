import { act, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router';
import { ThemeProvider } from 'styled-components';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { TranscriptionRequest } from '../../../features/transcription-request';

const state = vi.hoisted(() => ({
  keycloak: {
    authenticated: true,
    instance: { authServerUrl: 'https://sso.example.com/auth', login: vi.fn() },
  },
  requestTranscript: vi.fn(),
}));

vi.mock('@/shared', () => ({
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
vi.mock('@/subscriber/store/hooks', () => ({
  useWorkOrders: () => [{}, { requestTranscript: state.requestTranscript }],
}));

const renderPage = (path: string) =>
  render(
    <ThemeProvider theme={{ css: {} }}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="/transcribe/:id" element={<TranscriptionRequest />} />
          <Route path="/view/:id" element={<div>Content view</div>} />
        </Routes>
      </MemoryRouter>
    </ThemeProvider>,
  );

const heading = () => screen.getByRole('heading', { level: 1 });

const statusError = (status?: number) =>
  Object.assign(new Error('Request failed'), status ? { response: { status } } : {});

describe('TranscriptionRequest', () => {
  beforeEach(() => {
    state.keycloak.authenticated = true;
    state.keycloak.instance.login.mockReset();
    state.requestTranscript.mockReset().mockResolvedValue({ status: 200 });
  });

  it('asks a signed-out visitor to sign in and sends nothing', async () => {
    state.keycloak.authenticated = false;
    await act(async () => {
      renderPage('/transcribe/5?headline=H&source=S');
    });
    expect(heading()).toHaveTextContent('Request a transcript');
    expect(screen.getByText(/Sign in to request a transcript of this item/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Sign in with IDIR' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Request transcript' })).not.toBeInTheDocument();
    expect(screen.getByText('H')).toBeInTheDocument();
    expect(screen.getByText('S')).toBeInTheDocument();
    expect(state.requestTranscript).not.toHaveBeenCalled();
  });

  it('shows the confirm button to a signed-in user and sends nothing on load', async () => {
    await act(async () => {
      renderPage('/transcribe/5?headline=H&source=S');
    });
    expect(heading()).toHaveTextContent('Request a transcript');
    expect(screen.getByRole('button', { name: 'Request transcript' })).toBeEnabled();
    expect(state.requestTranscript).not.toHaveBeenCalled();
  });

  it('posts once with the route id, also when pressed again while pending', async () => {
    let resolve: (value: { status: number }) => void = () => {};
    state.requestTranscript.mockReturnValue(new Promise((r) => (resolve = r)));
    renderPage('/transcribe/5');
    const button = screen.getByRole('button', { name: 'Request transcript' });
    fireEvent.click(button);
    fireEvent.click(button);
    expect(state.requestTranscript).toHaveBeenCalledTimes(1);
    expect(state.requestTranscript).toHaveBeenCalledWith(5);
    expect(screen.getByRole('button', { name: 'Requesting…' })).toBeDisabled();
    expect(screen.getByRole('status')).toHaveTextContent('Requesting transcript');
    await act(async () => resolve({ status: 200 }));
    expect(heading()).toHaveTextContent('Transcript request received');
    expect(state.requestTranscript).toHaveBeenCalledTimes(1);
  });

  it.each([200, 208])('shows the same received state for a %s answer', async (status) => {
    state.requestTranscript.mockResolvedValue({ status });
    renderPage('/transcribe/5?headline=H');
    await act(async () => {
      fireEvent.click(screen.getByRole('button', { name: 'Request transcript' }));
    });
    expect(heading()).toHaveTextContent('Transcript request received');
    expect(screen.getByText('No further action is needed.')).toBeInTheDocument();
    expect(screen.getByText('H')).toBeInTheDocument();
    expect(screen.queryByText(/email|already/i)).not.toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'View this item' })).toHaveAttribute('href', '/view/5');
    expect(heading()).toHaveFocus();
  });

  it.each([
    [400, 'Request not available', 'A transcript cannot be requested for this item.'],
    [401, 'Sign in again', 'Your session has ended. Sign in again to continue.'],
    [403, 'Request not available', 'Your account cannot request a transcript of this item.'],
    [404, 'Item not found', 'This item could not be found. It may have been removed.'],
  ])('shows the result of a %s answer', async (status, title, body) => {
    state.requestTranscript.mockRejectedValue(statusError(status));
    renderPage('/transcribe/5');
    await act(async () => {
      fireEvent.click(screen.getByRole('button', { name: 'Request transcript' }));
    });
    expect(heading()).toHaveTextContent(title);
    expect(screen.getByText(new RegExp(body))).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Request transcript|Try again/ })).toBeNull();
    expect(heading()).toHaveFocus();
  });

  it('offers sign-in after the session has ended', async () => {
    state.requestTranscript.mockRejectedValue(statusError(401));
    renderPage('/transcribe/5');
    await act(async () => {
      fireEvent.click(screen.getByRole('button', { name: 'Request transcript' }));
    });
    expect(screen.getByRole('button', { name: 'Sign in with IDIR' })).toBeInTheDocument();
  });

  it.each([
    ['a 500 answer', statusError(500)],
    ['no answer', statusError()],
  ])('shows a failure for %s and sends again on Try again', async (_, error) => {
    state.requestTranscript.mockRejectedValueOnce(error);
    renderPage('/transcribe/5');
    await act(async () => {
      fireEvent.click(screen.getByRole('button', { name: 'Request transcript' }));
    });
    expect(heading()).toHaveTextContent('Request not sent');
    expect(screen.getByRole('alert')).toHaveTextContent('Something went wrong');
    const retry = screen.getByRole('button', { name: 'Try again' });
    expect(retry).toHaveFocus();
    await act(async () => {
      fireEvent.click(retry);
    });
    expect(state.requestTranscript).toHaveBeenCalledTimes(2);
    expect(heading()).toHaveTextContent('Transcript request received');
  });

  it('ignores a uid in the address', async () => {
    renderPage('/transcribe/5?uid=9&headline=H');
    expect(state.requestTranscript).not.toHaveBeenCalled();
    expect(screen.queryByText('9')).not.toBeInTheDocument();
    await act(async () => {
      fireEvent.click(screen.getByRole('button', { name: 'Request transcript' }));
    });
    expect(state.requestTranscript).toHaveBeenCalledTimes(1);
    expect(state.requestTranscript).toHaveBeenCalledWith(5);
  });

  it('shows item details from the address as text and shortens a long headline', () => {
    const long = 'a'.repeat(1000);
    renderPage(`/transcribe/5?headline=${encodeURIComponent('<b>x</b>')}&source=${long}`);
    expect(screen.getByText('<b>x</b>')).toBeInTheDocument();
    expect(document.querySelector('b')).toBeNull();
    expect(screen.getByText(`${'a'.repeat(100)}…`)).toBeInTheDocument();
  });

  it('cuts a long headline at 300 characters', () => {
    renderPage(`/transcribe/5?headline=${'h'.repeat(1000)}`);
    expect(screen.getByText(`${'h'.repeat(300)}…`)).toBeInTheDocument();
  });

  it('says when the link has no item details', () => {
    renderPage('/transcribe/5');
    expect(screen.getByText('Item details are not included in this link.')).toBeInTheDocument();
  });

  it.each(['abc', '0', '-3', '5.5'])('shows not found for the id %s', (id) => {
    renderPage(`/transcribe/${id}?headline=H`);
    expect(heading()).toHaveTextContent('Item not found');
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
    expect(screen.queryByText('H')).not.toBeInTheDocument();
    expect(state.requestTranscript).not.toHaveBeenCalled();
  });

  it('sets the document title', () => {
    renderPage('/transcribe/5');
    expect(document.title).toBe('Request a transcript');
  });
});
