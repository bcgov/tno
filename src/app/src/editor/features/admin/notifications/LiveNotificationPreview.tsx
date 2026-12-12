import { type AxiosError } from 'axios';
import { useFormikContext } from 'formik';
import React from 'react';
import { toast } from 'react-toastify';

import { useNotifications } from '@/editor/store/hooks/admin';
import {
  Button,
  ButtonVariant,
  Col,
  FieldSize,
  OptionItem,
  Row,
  Select,
  Text,
  TextArea,
  useLoadOnChange,
  type ILiveKeywordAlertModel,
  type ILiveNotificationTestModel,
  type INotificationModel,
  type INotificationResultModel,
} from '@/shared';
import { dayjs } from '@/shared/utils/date';

const SAMPLE = 0;

/**
 * Preview a live keyword group's notification, and send a test email of it, for one of the group's
 * past alerts or for sample data.
 */
export const LiveNotificationPreview: React.FC = () => {
  const { values } = useFormikContext<INotificationModel>();
  const [, { findLiveAlerts, previewLiveNotification, sendLiveNotification }] = useNotifications();

  const [alerts, setAlerts] = React.useState<ILiveKeywordAlertModel[]>([]);
  const [alertId, setAlertId] = React.useState(SAMPLE);
  const [sample, setSample] = React.useState({ eventName: '', keyword: '', excerpt: '' });
  const [to, setTo] = React.useState('');
  const [preview, setPreview] = React.useState<INotificationResultModel>();
  // Why the preview failed, shown as text (it may contain markup from the template).
  const [failure, setFailure] = React.useState<{ error: string; details: string }>();

  useLoadOnChange(values.id, () => {
    if (!values.id) return;
    findLiveAlerts(values.id)
      .then(setAlerts)
      .catch(() => {});
  });

  const options = [
    new OptionItem('Sample data', SAMPLE),
    ...alerts.map(
      (a) =>
        new OptionItem(
          `${a.liveEventName}: "${a.keyword}" (${dayjs(a.createdOn).format('YYYY-MM-DD h:mm a')})`,
          a.id,
        ),
    ),
  ];

  const test = (): ILiveNotificationTestModel => ({
    liveKeywordAlertId: alertId === SAMPLE ? undefined : alertId,
    ...sample,
  });

  const keyword = values.liveKeywordGroup?.keywords.find((k) => k.trim()) ?? 'keyword';

  return (
    <>
      <h2>{values.liveKeywordGroup?.name ?? values.name}</h2>
      <p>
        Preview the alert email with your unsaved changes, using one of this group's past alerts or
        sample data. A test email uses the saved notification and is sent only to the address you
        enter, never to the group's subscribers.
      </p>
      <Row gap="1rem" alignItems="flex-start">
        <Col flex="1">
          <Select
            name="liveAlert"
            label="Preview with"
            options={options}
            isClearable={false}
            value={options.find((o) => o.value === alertId)}
            onChange={(option) => setAlertId(Number((option as OptionItem)?.value ?? SAMPLE))}
            width={FieldSize.Stretch}
          />
          {alertId === SAMPLE && (
            <>
              <Text
                name="sampleEventName"
                label="Event name"
                placeholder="Sample live event"
                value={sample.eventName}
                onChange={(e) => setSample({ ...sample, eventName: e.target.value })}
              />
              <Text
                name="sampleKeyword"
                label="Keyword"
                placeholder={keyword}
                value={sample.keyword}
                onChange={(e) => setSample({ ...sample, keyword: e.target.value })}
              />
              <TextArea
                name="sampleExcerpt"
                label="Transcript excerpt"
                placeholder={`A sample transcript excerpt that mentions ${keyword}.`}
                rows={3}
                value={sample.excerpt}
                onChange={(e) => setSample({ ...sample, excerpt: e.target.value })}
              />
            </>
          )}
          <Row>
            <Button
              variant={ButtonVariant.success}
              onClick={async () => {
                try {
                  setFailure(undefined);
                  setPreview(
                    await previewLiveNotification(values.id, {
                      ...test(),
                      notification: { ...values, instances: [] },
                    }),
                  );
                } catch (ex) {
                  // Show why the template failed, e.g. a Razor compile error.
                  const data = (ex as AxiosError).response?.data as any;
                  setPreview(undefined);
                  setFailure({
                    error: `${data?.error ?? 'The preview failed'}`,
                    details: [data?.details, data?.stackTrace].filter((v) => v).join('\n'),
                  });
                }
              }}
            >
              Generate Preview
            </Button>
          </Row>
        </Col>
        <Col>
          <Text
            name="to"
            label="Send Test Email To"
            type="email"
            value={to}
            onChange={(e) => setTo(e.target.value)}
          >
            <Button
              variant={ButtonVariant.secondary}
              disabled={!to.trim()}
              onClick={async () => {
                try {
                  await sendLiveNotification(values.id, to.trim(), test());
                  toast.success(`A test email has been requested for ${to.trim()}.`);
                } catch {}
              }}
            >
              Send
            </Button>
          </Text>
        </Col>
      </Row>
      <Col className="preview-notification">
        {failure && (
          <div className="preview-failure" role="alert">
            <strong>{failure.error}</strong>
            {failure.details && <pre>{failure.details}</pre>}
          </div>
        )}
        <div
          className="preview-subject"
          dangerouslySetInnerHTML={{ __html: preview?.subject ?? '' }}
        ></div>
        <div
          className="preview-body"
          dangerouslySetInnerHTML={{ __html: preview?.body ?? '' }}
        ></div>
      </Col>
    </>
  );
};
