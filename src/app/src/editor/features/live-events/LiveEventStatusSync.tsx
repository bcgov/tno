import { useFormikContext } from 'formik';
import React from 'react';

import { useApiHub } from '@/editor/store/hooks';
import { ILiveEventModel, MessageTargetKey } from '@/shared';

/**
 * Keeps the form's event status current when it changes elsewhere: started or stopped by another
 * editor, or stopped by the service after silence. Only the status fields change, so unsaved edits
 * to the rest of the form are kept.
 */
export const LiveEventStatusSync: React.FC = () => {
  const { values, setValues } = useFormikContext<ILiveEventModel>();
  const hub = useApiHub();
  const id = values.id;

  const onEventUpdated = React.useCallback(
    (updated: ILiveEventModel) => {
      if (!id || updated.id !== id) return;
      setValues(
        (current) => ({
          ...current,
          status: updated.status,
          startedOn: updated.startedOn,
          endedOn: updated.endedOn,
          endReason: updated.endReason,
          contentId: updated.contentId,
          replayUntil: updated.replayUntil,
          version: updated.version,
        }),
        false,
      );
    },
    [id, setValues],
  );
  hub.useHubEffect(MessageTargetKey.LiveEventUpdated, onEventUpdated);

  return null;
};
