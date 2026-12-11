import { HubConnectionState } from '@microsoft/signalr';
import { act, renderHook, waitFor } from '@testing-library/react';
import { AxiosResponse } from 'axios';
import { describe, expect, it, vi } from 'vitest';

import { ILiveTranscriptModel, MessageTargetKey } from './api';
import { ILiveTranscriptHub, useLiveTranscript } from './useLiveTranscript';

const line = (sequence: number, liveEventId = 1): ILiveTranscriptModel =>
  ({ liveEventId, sequence, text: `line ${sequence}`, startedOn: '' }) as ILiveTranscriptModel;

const response = (data: ILiveTranscriptModel[]) =>
  Promise.resolve({ data } as AxiosResponse<ILiveTranscriptModel[]>);

/** A hub whose messages the test sends with `emit`. */
const fakeHub = () => {
  const handlers = new Map<MessageTargetKey, (...args: any[]) => void>();
  const hub: ILiveTranscriptHub = {
    state: HubConnectionState.Connected,
    send: vi.fn(() => Promise.resolve()),
    useHubEffect: (target, method) => {
      handlers.set(target, method);
    },
  };
  const emit = (target: MessageTargetKey, value: ILiveTranscriptModel) =>
    act(() => handlers.get(target)?.(value));
  return { hub, emit };
};

describe('useLiveTranscript', () => {
  it('loads the transcript, then follows new lines and catches up on a gap', async () => {
    const { hub, emit } = fakeHub();
    const find = vi.fn((_id: number, after?: number) =>
      after === undefined ? response([line(1), line(2)]) : response([line(3), line(4)]),
    );
    const { result } = renderHook(() => useLiveTranscript(1, true, hub, find));

    await waitFor(() => expect(result.current.lines.map((l) => l.sequence)).toEqual([1, 2]));
    expect(hub.send).toHaveBeenCalledWith('JoinRoom', ['live-event-1']);

    // The interim line shows until the final line replaces it.
    emit(MessageTargetKey.LiveTranscriptInterim, line(3));
    expect(result.current.interim?.sequence).toBe(3);

    // The next line in order is added without a request.
    find.mockClear();
    emit(MessageTargetKey.LiveTranscript, line(3));
    expect(result.current.lines.map((l) => l.sequence)).toEqual([1, 2, 3]);
    expect(result.current.interim).toBeUndefined();
    expect(find).not.toHaveBeenCalled();

    // A gap (5 after 3) fetches what was missed after the last line.
    emit(MessageTargetKey.LiveTranscript, line(5));
    await waitFor(() => expect(find).toHaveBeenCalledWith(1, 3));
  });

  it('ignores other events and does not join a room when the event is not live', async () => {
    const { hub, emit } = fakeHub();
    const find = vi.fn(() => response([line(1)]));
    const { result } = renderHook(() => useLiveTranscript(1, false, hub, find));

    await waitFor(() => expect(result.current.lines).toHaveLength(1));
    emit(MessageTargetKey.LiveTranscript, line(2, 99));
    expect(result.current.lines).toHaveLength(1);
    expect(hub.send).not.toHaveBeenCalled();
  });
});
