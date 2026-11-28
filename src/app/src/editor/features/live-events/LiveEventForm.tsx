import React from 'react';
import { useNavigate, useParams } from 'react-router';
import { toast } from 'react-toastify';

import { FormikForm } from '@/editor/components/formik';
import { useLiveEvents, useLookup } from '@/editor/store/hooks';
import {
  Button,
  ButtonVariant,
  Col,
  FieldSize,
  FormikCheckbox,
  FormikSelect,
  FormikText,
  FormikTextArea,
  getSortableOptions,
  IconButton,
  ILiveEventModel,
  ILiveSourceModel,
  ILiveTranscriptModel,
  LiveEventStatusName,
  Modal,
  OptionItem,
  Row,
  Show,
  Tab,
  Tabs,
  useLoadOnChange,
  useModal,
} from '@/shared';
import { dayjs } from '@/shared/utils/date';

import { defaultLiveEvent } from './constants';
import { LiveKeywordGroups } from './LiveKeywordGroups';
import * as styled from './styled';

interface ILiveEventForm extends ILiveEventModel {
  /** The scheduled start in the browser's time zone (datetime-local). */
  scheduledStart: string;
  /** The scheduled end in the browser's time zone (datetime-local). */
  scheduledEnd: string;
}

const toLocal = (value?: string) => (value ? dayjs(value).format('YYYY-MM-DDTHH:mm') : '');
const toUtc = (value: string) => (value ? dayjs(value).toISOString() : undefined);
const toForm = (event: ILiveEventModel): ILiveEventForm => ({
  ...event,
  scheduledStart: toLocal(event.scheduledStartOn),
  scheduledEnd: toLocal(event.scheduledEndOn),
});

/** Schedule a live event, choose how its recording is saved as content, and start or stop it. */
const LiveEventForm: React.FC = () => {
  const { id } = useParams();
  const navigate = useNavigate();
  const api = useLiveEvents();
  const [lookups] = useLookup();
  const { toggle, isShowing } = useModal();
  const eventId = Number(id);
  const [event, setEvent] = React.useState<ILiveEventForm>(toForm(defaultLiveEvent));
  const [sources, setSources] = React.useState<ILiveSourceModel[]>([]);
  const [transcript, setTranscript] = React.useState<ILiveTranscriptModel[]>([]);
  const [active, setActive] = React.useState<'details' | 'transcript' | 'keywords'>('details');

  useLoadOnChange('live-sources', () =>
    api
      .findLiveSources()
      .then((response) => setSources(response.data))
      .catch(() => {}),
  );

  useLoadOnChange(eventId, () => {
    if (!eventId) return;
    api
      .getLiveEvent(eventId)
      .then((response) => setEvent(toForm(response.data)))
      .catch(() => {});
  });

  const loadTranscript = React.useCallback(() => {
    if (!eventId) return;
    api
      .findTranscripts(eventId)
      .then((response) => setTranscript(response.data))
      .catch(() => {});
  }, [api, eventId]);

  // The transcript is loaded each time its tab opens, so a live event shows its latest lines.
  useLoadOnChange([active, eventId], () => {
    if (active === 'transcript') loadTranscript();
  });

  const liveSourceOptions = sources.map((s) => new OptionItem(s.name, s.id));
  const sourceOptions = getSortableOptions(lookups.sources, event.sourceId);
  const mediaTypeOptions = getSortableOptions(lookups.mediaTypes, event.mediaTypeId);
  const licenseOptions = getSortableOptions(lookups.licenses, event.licenseId);

  const save = async (values: ILiveEventForm) => {
    const model: ILiveEventModel = {
      ...values,
      scheduledStartOn: toUtc(values.scheduledStart),
      scheduledEndOn: toUtc(values.scheduledEnd),
    };
    const response = model.id ? await api.updateLiveEvent(model) : await api.addLiveEvent(model);
    setEvent(toForm(response.data));
    toast.success(`${response.data.name} has been saved.`);
    if (!values.id) navigate(`/live-events/${response.data.id}`);
    return response.data;
  };

  const change = async (action: 'start' | 'stop' | 'cancel') => {
    try {
      const response =
        action === 'start'
          ? await api.startLiveEvent(event.id)
          : action === 'stop'
            ? await api.stopLiveEvent(event.id)
            : await api.cancelLiveEvent(event.id);
      setEvent(toForm(response.data));
      toast.success(`${response.data.name} is ${response.data.status.toLowerCase()}.`);
    } catch {}
  };

  return (
    <styled.LiveEvents>
      <FormikForm
        initialValues={event}
        onSubmit={async (values, { setSubmitting }) => {
          try {
            await save(values);
          } catch {}
          setSubmitting(false);
        }}
      >
        {({ isSubmitting, values }) => (
          <Col className="form-inputs" gap="0.5rem">
            <Row className="page-header" justifyContent="space-between" alignItems="center">
              <IconButton
                iconType="back"
                label="Back to Live Events"
                className="back-button"
                onClick={() => navigate('/live-events')}
              />
              <Row gap="0.5rem" className="event-actions">
                <Button type="submit" disabled={isSubmitting}>
                  Save
                </Button>
                <Show visible={!!values.id && values.status !== LiveEventStatusName.Live}>
                  <Button variant={ButtonVariant.danger} onClick={toggle}>
                    Delete
                  </Button>
                </Show>
              </Row>
            </Row>
            <Show visible={!!values.id}>
              <Row gap="1rem" alignItems="center">
                <span className={`status ${values.status.toLowerCase()}`}>{values.status}</span>
                {values.startedOn && (
                  <span>Started {dayjs(values.startedOn).format('YYYY-MM-DD h:mm a')}</span>
                )}
                {values.endedOn && (
                  <span>
                    Ended {dayjs(values.endedOn).format('YYYY-MM-DD h:mm a')}{' '}
                    {values.endReason ? `(${values.endReason})` : ''}
                  </span>
                )}
                {values.contentId && (
                  <Button
                    variant={ButtonVariant.link}
                    onClick={() => navigate(`/contents/${values.contentId}`)}
                  >
                    Saved as content {values.contentId}
                  </Button>
                )}
                <Show visible={values.status === LiveEventStatusName.Scheduled}>
                  <Button
                    variant={ButtonVariant.success}
                    disabled={
                      isSubmitting || !values.sourceId || !values.mediaTypeId || !values.licenseId
                    }
                    title={
                      !values.sourceId || !values.mediaTypeId || !values.licenseId
                        ? 'Choose a source, media type and licence first'
                        : undefined
                    }
                    onClick={() => change('start')}
                  >
                    Start
                  </Button>
                  <Button variant={ButtonVariant.secondary} onClick={() => change('cancel')}>
                    Cancel event
                  </Button>
                </Show>
                <Show visible={values.status === LiveEventStatusName.Live}>
                  <Button variant={ButtonVariant.danger} onClick={() => change('stop')}>
                    Stop
                  </Button>
                </Show>
              </Row>
            </Show>
            <Tabs
              tabs={
                <>
                  <Tab
                    label="Details"
                    onClick={() => setActive('details')}
                    active={active === 'details'}
                  />
                  <Show visible={!!values.id}>
                    <Tab
                      label="Transcript"
                      onClick={() => setActive('transcript')}
                      active={active === 'transcript'}
                    />
                  </Show>
                  <Tab
                    label="Keyword groups"
                    onClick={() => setActive('keywords')}
                    active={active === 'keywords'}
                  />
                </>
              }
            >
              <Col className="form-container" gap="0.5rem">
                <Show visible={active === 'details'}>
                  <FormikText width={FieldSize.Large} name="name" label="Name" required />
                  <FormikTextArea name="description" label="Description" width={FieldSize.Large} />
                  <FormikSelect
                    width={FieldSize.Large}
                    label="Capture station"
                    name="liveSourceId"
                    tooltip="The device that streams the audio"
                    options={liveSourceOptions}
                    value={liveSourceOptions.find((o) => o.value === values.liveSourceId) ?? ''}
                    isClearable={false}
                    isDisabled={values.status === LiveEventStatusName.Live}
                    required
                  />
                  <Row gap="1rem">
                    <FormikText
                      name="scheduledStart"
                      label="Scheduled start"
                      type="datetime-local"
                    />
                    <FormikText name="scheduledEnd" label="Scheduled end" type="datetime-local" />
                  </Row>
                  <FormikCheckbox
                    name="saveAsContent"
                    label="Save the recording and transcript as content when the event ends"
                    disabled={!!values.contentId}
                  />
                  <p>
                    The content is saved with this source, media type and licence. They are required
                    to start the event, whether or not it is saved as content.
                  </p>
                  <FormikSelect
                    width={FieldSize.Large}
                    label="Source"
                    name="sourceId"
                    options={sourceOptions}
                    value={sourceOptions.find((o) => o.value === values.sourceId) ?? ''}
                  />
                  <FormikSelect
                    width={FieldSize.Large}
                    label="Media type"
                    name="mediaTypeId"
                    options={mediaTypeOptions}
                    value={mediaTypeOptions.find((o) => o.value === values.mediaTypeId) ?? ''}
                  />
                  <FormikSelect
                    width={FieldSize.Large}
                    label="Licence"
                    name="licenseId"
                    options={licenseOptions}
                    value={licenseOptions.find((o) => o.value === values.licenseId) ?? ''}
                  />
                  <FormikCheckbox label="Visible to subscribers" name="isEnabled" />
                </Show>
                <Show visible={active === 'transcript'}>
                  <Row justifyContent="space-between" alignItems="center">
                    <span>
                      {transcript.length
                        ? `${transcript.length} lines`
                        : 'There is no transcript for this event yet.'}
                    </span>
                    <IconButton iconType="reset" title="Refresh" onClick={loadTranscript} />
                  </Row>
                  <Show visible={!!transcript.length}>
                    <div className="transcript">
                      {transcript.map((t) => (
                        <div key={t.sequence} className="line">
                          <span className="time">{dayjs(t.startedOn).format('h:mm:ss a')}</span>
                          {t.text}
                        </div>
                      ))}
                    </div>
                  </Show>
                </Show>
                <Show visible={active === 'keywords'}>
                  <LiveKeywordGroups />
                </Show>
              </Col>
            </Tabs>
            <Modal
              headerText="Confirm Removal"
              body="Are you sure you wish to delete this live event and its transcript?"
              isShowing={isShowing}
              hide={toggle}
              type="delete"
              confirmText="Yes, Remove It"
              onConfirm={async () => {
                try {
                  await api.deleteLiveEvent(event);
                  toast.success(`${event.name} has been deleted.`);
                  navigate('/live-events');
                } finally {
                  toggle();
                }
              }}
            />
          </Col>
        )}
      </FormikForm>
    </styled.LiveEvents>
  );
};

export default LiveEventForm;
