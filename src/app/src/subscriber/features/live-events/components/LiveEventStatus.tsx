import React from 'react';

import { ILiveEventModel, LiveEventStatusName } from '@/shared';
import { dayjs } from '@/shared/utils/date';

/** The status of a live event: a LIVE badge, when it is scheduled, or when it ended. */
export const LiveEventStatus: React.FC<{ event: ILiveEventModel }> = ({ event }) => {
  switch (event.status) {
    case LiveEventStatusName.Live:
      return (
        <span className="status live">
          <span className="dot" aria-hidden /> LIVE
          {event.startedOn ? ` since ${dayjs(event.startedOn).format('h:mm a')}` : ''}
        </span>
      );
    case LiveEventStatusName.Scheduled:
      return (
        <span className="status scheduled">
          {event.scheduledStartOn
            ? `Scheduled ${dayjs(event.scheduledStartOn).format('ddd MMM D, h:mm a')}`
            : 'Upcoming'}
        </span>
      );
    case LiveEventStatusName.Ended:
      return (
        <span className="status ended">
          Ended {event.endedOn ? dayjs(event.endedOn).format('ddd MMM D, h:mm a') : ''}
        </span>
      );
    default:
      return <span className="status">{event.status}</span>;
  }
};
