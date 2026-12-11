import { HubConnectionState } from '@microsoft/signalr';
import { AxiosResponse } from 'axios';
import React from 'react';

import { ILiveTranscriptModel, MessageTargetKey } from './api';
import { useLoadOnChange } from './useLoadOnChange';

/** The SignalR room of a live event. */
export const liveEventRoom = (id: number) => `live-event-${id}`;

/** The part of a design's SignalR hub controller the live transcript needs. */
export interface ILiveTranscriptHub {
  /** The state of the hub connection. */
  state: HubConnectionState;
  /** Send a message to the hub. */
  send: (target: string, args: any[]) => Promise<void>;
  /** Listen to a hub message for the life of the component. */
  useHubEffect: (target: MessageTargetKey, newMethod: (...args: any[]) => void) => void;
}

/**
 * The transcript of a live event: loads what has been said, then follows new lines over SignalR.
 * After a reconnect it catches up on the lines it missed.
 * @param id The live event.
 * @param live Whether the event is live (follow it) or not (load once).
 * @param hub The design's SignalR hub controller.
 * @param findTranscripts Fetches the event's lines, only those after `afterSequence` when given.
 * @returns The final lines, in order, and the line currently being recognized.
 */
export const useLiveTranscript = (
  id: number,
  live: boolean,
  hub: ILiveTranscriptHub,
  findTranscripts: (
    id: number,
    afterSequence?: number,
  ) => Promise<AxiosResponse<ILiveTranscriptModel[]>>,
) => {
  const [lines, setLines] = React.useState<ILiveTranscriptModel[]>([]);
  const [interim, setInterim] = React.useState<ILiveTranscriptModel>();
  const lastSequence = React.useRef(0);
  // The design's API hook may be recreated on each render; always call the latest one.
  const find = React.useRef(findTranscripts);
  find.current = findTranscripts;

  const add = React.useCallback((items: ILiveTranscriptModel[]) => {
    const added = items.filter((i) => i.sequence > lastSequence.current);
    if (!added.length) return;
    lastSequence.current = Math.max(...added.map((i) => i.sequence));
    setLines((current) => [...current, ...added].sort((a, b) => a.sequence - b.sequence));
    setInterim(undefined);
  }, []);

  const catchUp = React.useCallback(async () => {
    if (!id) return;
    try {
      const response = await find.current(id, lastSequence.current || undefined);
      add(response.data);
    } catch {}
  }, [add, id]);

  // Only when the event changes.
  useLoadOnChange(id, () => {
    lastSequence.current = 0;
    setLines([]);
    setInterim(undefined);
    catchUp();
  });

  React.useEffect(() => {
    if (!id || !live) return;
    const room = liveEventRoom(id);
    hub.send('JoinRoom', [room]).catch(() => {});
    return () => {
      hub.send('LeaveRoom', [room]).catch(() => {});
    };
    // The hub controller is recreated on each render; join once per event.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [id, live]);

  // Lines sent while the connection was down are fetched once it is back.
  React.useEffect(() => {
    if (live && hub.state === HubConnectionState.Connected) catchUp();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [hub.state, live]);

  const onTranscript = React.useCallback(
    (line: ILiveTranscriptModel) => {
      if (line.liveEventId !== id) return;
      if (line.sequence === lastSequence.current + 1) add([line]);
      else if (line.sequence > lastSequence.current) catchUp();
    },
    [add, catchUp, id],
  );
  const onInterim = React.useCallback(
    (line: ILiveTranscriptModel) => {
      if (line.liveEventId === id) setInterim(line);
    },
    [id],
  );
  hub.useHubEffect(MessageTargetKey.LiveTranscript, onTranscript);
  hub.useHubEffect(MessageTargetKey.LiveTranscriptInterim, onInterim);

  return { lines, interim };
};
