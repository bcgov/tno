import React from 'react';
import { useNavigate, useParams } from 'react-router';
import { toast } from 'react-toastify';

import { FormikForm } from '@/editor/components/formik';
import { useLiveSources } from '@/editor/store/hooks';
import {
  Button,
  ButtonVariant,
  Col,
  FieldSize,
  FormikCheckbox,
  FormikText,
  FormikTextArea,
  IconButton,
  ILiveSourceModel,
  Modal,
  Row,
  Show,
  useLoadOnChange,
  useModal,
} from '@/shared';
import { dayjs } from '@/shared/utils/date';

import { defaultLiveSource } from './constants';
import * as styled from './styled';

/** Add or edit a capture station; its ingest key is shown once, when it is created or replaced. */
const LiveSourceForm: React.FC = () => {
  const { id } = useParams();
  const navigate = useNavigate();
  const api = useLiveSources();
  const { toggle, isShowing } = useModal();
  const { toggle: toggleRotate, isShowing: isShowingRotate } = useModal();
  const sourceId = Number(id);
  const [source, setSource] = React.useState<ILiveSourceModel>(defaultLiveSource);
  const [ingestKey, setIngestKey] = React.useState<string>();

  useLoadOnChange(sourceId, () => {
    if (!sourceId) return;
    api
      .getLiveSource(sourceId)
      .then((response) => setSource(response.data))
      .catch(() => {});
  });

  return (
    <styled.LiveSources>
      <IconButton
        iconType="back"
        label="Back to Live Sources"
        className="back-button"
        onClick={() => navigate('/admin/live-sources')}
      />
      <Show visible={!!ingestKey}>
        <div className="ingest-key" role="alert">
          <strong>Ingest key for {source.name}</strong>
          <code>{ingestKey}</code>
          Copy it to the capture station's configuration now (LIVE_INGEST_KEY). It is not shown
          again; if it is lost, replace it.
          <Row gap="0.5rem">
            <Button
              variant={ButtonVariant.secondary}
              onClick={() => navigator.clipboard?.writeText(ingestKey ?? '')}
            >
              Copy
            </Button>
            <Button variant={ButtonVariant.secondary} onClick={() => setIngestKey(undefined)}>
              Done
            </Button>
          </Row>
        </div>
      </Show>
      <FormikForm
        initialValues={source}
        onSubmit={async (values, { setSubmitting }) => {
          try {
            if (values.id) {
              const response = await api.updateLiveSource(values);
              setSource(response.data);
            } else {
              const response = await api.addLiveSource(values);
              setSource(response.data.source);
              setIngestKey(response.data.ingestKey);
              navigate(`/admin/live-sources/${response.data.source.id}`, { replace: true });
            }
            toast.success(`${values.name} has been saved.`);
          } catch {}
          setSubmitting(false);
        }}
      >
        {({ isSubmitting, values }) => (
          <Col className="form-inputs" gap="0.5rem">
            <FormikText width={FieldSize.Large} name="name" label="Name" required />
            <FormikTextArea name="description" label="Description" width={FieldSize.Large} />
            <FormikText
              width={FieldSize.Small}
              name="language"
              label="Language"
              tooltip="The language spoken, for speech recognition (e.g. en-CA, fr-CA)"
            />
            <FormikCheckbox label="Is Enabled" name="isEnabled" />
            <Show visible={!!values.id}>
              <p>
                Last audio received:{' '}
                {values.lastAudioOn
                  ? dayjs(values.lastAudioOn).format('YYYY-MM-DD h:mm:ss a')
                  : 'never'}
              </p>
            </Show>
            <Row gap="0.5rem">
              <Button type="submit" disabled={isSubmitting}>
                Save
              </Button>
              <Show visible={!!values.id}>
                <Button variant={ButtonVariant.secondary} onClick={toggleRotate}>
                  Replace ingest key
                </Button>
                <Button variant={ButtonVariant.danger} onClick={toggle}>
                  Delete
                </Button>
              </Show>
            </Row>
            <Modal
              headerText="Replace ingest key"
              body="The current key stops working immediately; the capture station must be given the new key. Continue?"
              isShowing={isShowingRotate}
              hide={toggleRotate}
              type="default"
              confirmText="Yes, replace it"
              onConfirm={async () => {
                try {
                  const response = await api.rotateKey(source.id);
                  setSource(response.data.source);
                  setIngestKey(response.data.ingestKey);
                } finally {
                  toggleRotate();
                }
              }}
            />
            <Modal
              headerText="Confirm Removal"
              body="Are you sure you wish to delete this live source? Sources with events cannot be deleted; disable them instead."
              isShowing={isShowing}
              hide={toggle}
              type="delete"
              confirmText="Yes, Remove It"
              onConfirm={async () => {
                try {
                  await api.deleteLiveSource(source);
                  toast.success(`${source.name} has been deleted.`);
                  navigate('/admin/live-sources');
                } finally {
                  toggle();
                }
              }}
            />
          </Col>
        )}
      </FormikForm>
    </styled.LiveSources>
  );
};

export default LiveSourceForm;
