import React from 'react';
import { toast } from 'react-toastify';
import styled from 'styled-components';

import { FormikForm } from '@/editor/components/formik';
import { FormPage } from '@/editor/components/formpage';
import { useLookup } from '@/editor/store/hooks';
import { useSettings, useUsers } from '@/editor/store/hooks/admin';
import {
  Button,
  Checkbox,
  Col,
  OptionItem,
  Row,
  Select,
  Show,
  type ISettingModel,
  type IUserModel,
} from '@/shared';
import {
  defaultFeaturePolicies,
  parseFeaturePolicies,
  subscriberFeatures,
  subscriberFeaturesSetting,
  type SubscriberFeaturePolicies,
} from '@/shared/features/subscriberFeatures';

const Page = styled(FormPage)`
  min-width: 0;
  .feature-row {
    padding: 1rem 0;
    border-bottom: 1px solid #d5d5d5;
    > .frm-in {
      flex: 1 1 18rem;
      min-width: 0;
    }
  }
  .feature-name {
    flex: 0 0 14rem;
    h2 {
      font-size: 1.1rem;
    }
  }
  .feature-toolbar {
    margin-bottom: 1rem;
  }
  .feature-actions {
    flex: 1;
  }
`;

/** Manage subscriber navigation and feature access without changing existing role permissions. */
const FeaturesPage = () => {
  const [, settingsApi] = useSettings();
  const [, usersApi] = useUsers();
  const [{ roles }] = useLookup();
  const apis = React.useRef({ settingsApi, usersApi });
  apis.current = { settingsApi, usersApi };
  const [setting, setSetting] = React.useState<ISettingModel>();
  const [policies, setPolicies] = React.useState(defaultFeaturePolicies);
  const [users, setUsers] = React.useState<Record<number, IUserModel>>({});
  const [resultIds, setResultIds] = React.useState<number[]>([]);
  const searchTimer = React.useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const [loading, setLoading] = React.useState(true);
  const [error, setError] = React.useState('');
  const [searching, setSearching] = React.useState(false);
  const [searchError, setSearchError] = React.useState('');
  const searchSequence = React.useRef(0);
  const searchStarted = React.useRef(false);
  const [attempt, retry] = React.useReducer((value: number) => value + 1, 0);

  React.useEffect(() => {
    let current = true;
    setLoading(true);
    setError('');
    apis.current.settingsApi
      .findAllSettings()
      .then(async (settings) => {
        const saved = settings.find((item) => item.name === subscriberFeaturesSetting);
        const parsed = parseFeaturePolicies(saved?.value);
        if (saved && !saved.isEnabled)
          Object.values(parsed).forEach((policy) => {
            policy.enabled = false;
          });
        if (!current) return;
        setSetting(saved);
        setPolicies(parsed);
        setLoading(false);
        const ids = [...new Set(Object.values(parsed).flatMap((policy) => policy.userIds))];
        const selectedUsers = await Promise.all(
          ids.map((id) => apis.current.usersApi.getUser(id).catch(() => undefined)),
        );
        if (current)
          setUsers((existing) => ({
            ...existing,
            ...Object.fromEntries(
              selectedUsers.filter((user) => !!user).map((user) => [user.id, user]),
            ),
          }));
      })
      .catch(() => {
        if (current) {
          setError('Unable to load feature settings. Retry before making changes.');
          setLoading(false);
        }
      });
    return () => {
      current = false;
    };
  }, [attempt]);

  React.useEffect(
    () => () => {
      clearTimeout(searchTimer.current);
      ++searchSequence.current;
    },
    [],
  );

  const findUsers = async (value: string) => {
    searchStarted.current = true;
    clearTimeout(searchTimer.current);
    const sequence = ++searchSequence.current;
    setSearching(true);
    setSearchError('');
    try {
      const result = await apis.current.usersApi.findUsers(
        {
          keyword: value.trim(),
          page: 1,
          quantity: 50,
        },
        true,
      );
      if (sequence === searchSequence.current) {
        setResultIds(result.items.map((user) => user.id));
        setUsers((existing) => ({
          ...existing,
          ...Object.fromEntries(result.items.map((user) => [user.id, user])),
        }));
      }
    } catch {
      if (sequence === searchSequence.current) {
        setResultIds([]);
        setSearchError('Unable to find users. Please try again.');
      }
    } finally {
      if (sequence === searchSequence.current) setSearching(false);
    }
  };

  const searchFromDropdown = (value: string) => {
    searchStarted.current = true;
    clearTimeout(searchTimer.current);
    ++searchSequence.current;
    setResultIds([]);
    setSearching(true);
    setSearchError('');
    searchTimer.current = setTimeout(() => void findUsers(value), 300);
  };

  const save = async (values: SubscriberFeaturePolicies) => {
    if (loading || error) return;
    try {
      const model: ISettingModel = {
        id: 0,
        name: subscriberFeaturesSetting,
        sortOrder: 0,
        description: 'Subscriber feature availability and role-or-user access.',
        ...setting,
        isEnabled: true,
        value: JSON.stringify(values),
      };
      const saved = setting
        ? await apis.current.settingsApi.updateSetting(model)
        : await apis.current.settingsApi.addSetting(model);
      setSetting(saved);
      setPolicies(values);
      toast.success('Feature access saved.');
    } catch {
      // The API wrapper reports the failure. Preserve the unsaved form.
    }
  };

  return (
    <Page>
      <h1>Features</h1>
      <p>
        Control access to these features in the subscriber app. An enabled feature is available to
        anyone with a selected role or to an explicitly selected user. Leave both lists empty to
        allow all subscribers.
      </p>
      <p>
        Existing permissions still apply. AI Analysis also requires Administrator access. Changes
        apply on the next page load or within one minute.
      </p>
      <Show visible={!!error}>
        <div role="alert">
          {error} <Button onClick={retry}>Retry</Button>
        </div>
      </Show>
      <FormikForm initialValues={policies} onSubmit={save} loading={loading}>
        {({ values, setFieldValue, isSubmitting, dirty }) => {
          const roleValues = [
            ...new Set([
              ...roles.map((role) => role.id),
              ...Object.values(values).flatMap((policy) => policy.roles),
            ]),
          ];
          const roleOptions = roleValues.map(
            (id) => new OptionItem(roles.find((role) => role.id === id)?.name ?? id, id),
          );
          const userIds = [
            ...new Set([
              ...resultIds,
              ...Object.values(values).flatMap((policy) => policy.userIds),
            ]),
          ];
          const userOptions = userIds.map((id) => {
            const user = users[id];
            return new OptionItem(
              user
                ? `${user.displayName || user.username} (${user.email || user.username})`
                : `User #${id}`,
              id,
            );
          });
          return (
            <>
              <Row className="field-row feature-toolbar" gap="1rem">
                <Show visible={searching}>
                  <span role="status">Finding users…</span>
                </Show>
                <Row className="feature-actions" justifyContent="flex-end">
                  <Button
                    type="submit"
                    disabled={loading || !!error || isSubmitting || (!dirty && !!setting)}
                  >
                    Save
                  </Button>
                </Row>
              </Row>
              <Show visible={!!searchError}>
                <div role="alert">{searchError}</div>
              </Show>
              {subscriberFeatures.map(({ key, label }) => (
                <Row key={key} className="field-row feature-row" gap="1rem">
                  <Col className="feature-name">
                    <h2>{label}</h2>
                    <Checkbox
                      name={`${key}.enabled`}
                      role="checkbox"
                      aria-checked={values[key].enabled}
                      aria-label={`${label} enabled`}
                      label="Enabled"
                      checked={values[key].enabled}
                      disabled={loading || !!error || isSubmitting}
                      onChange={(event) => setFieldValue(`${key}.enabled`, event.target.checked)}
                    />
                  </Col>
                  <Select
                    name={`${key}.roles`}
                    aria-label={`${label} roles`}
                    label="Roles"
                    isMulti
                    options={roleOptions}
                    width="100%"
                    placeholder="All subscribers when both lists are empty"
                    value={roleOptions.filter((option) => values[key].roles.includes(option.value))}
                    isDisabled={loading || !!error || isSubmitting}
                    onChange={(options) =>
                      setFieldValue(
                        `${key}.roles`,
                        ((options ?? []) as OptionItem<string>[]).map((option) => option.value),
                      )
                    }
                  />
                  <Select
                    name={`${key}.users`}
                    aria-label={`${label} users`}
                    label="Users"
                    isMulti
                    options={userOptions.filter((option) => resultIds.includes(option.value))}
                    isLoading={searching}
                    filterOption={null}
                    onMenuOpen={() => {
                      if (!searchStarted.current) void findUsers('');
                    }}
                    onInputChange={(value, action) => {
                      if (action.action === 'input-change') searchFromDropdown(value);
                    }}
                    noOptionsMessage={() =>
                      searchError || (searching ? 'Finding users…' : 'No users found.')
                    }
                    width="100%"
                    placeholder="Type a name or email to search"
                    value={userOptions.filter((option) =>
                      values[key].userIds.includes(option.value),
                    )}
                    isDisabled={loading || !!error || isSubmitting}
                    onChange={(options) =>
                      setFieldValue(
                        `${key}.userIds`,
                        ((options ?? []) as OptionItem<number>[]).map((option) => option.value),
                      )
                    }
                  />
                </Row>
              ))}
            </>
          );
        }}
      </FormikForm>
    </Page>
  );
};
export default FeaturesPage;
