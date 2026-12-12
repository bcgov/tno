export const subscriberFeatures = [
  { key: 'liveEvents', label: 'Live Events', path: '/live-events' },
  { key: 'aiAnalysis', label: 'AI Analysis', path: '/ai' },
  { key: 'amAnalysis', label: 'AM Analysis', path: '/landing/eventoftheday' },
  { key: 'eveningOverview', label: 'Evening Overview', path: '/landing/eveningoverview' },
  { key: 'pressGallery', label: 'Press Gallery', path: '/landing/pressgallery' },
] as const;

export type SubscriberFeatureKey = (typeof subscriberFeatures)[number]['key'];
export interface ISubscriberFeaturePolicy {
  enabled: boolean;
  roles: string[];
  userIds: number[];
}
export type SubscriberFeaturePolicies = Record<SubscriberFeatureKey, ISubscriberFeaturePolicy>;
export const subscriberFeaturesSetting = 'SubscriberFeatures';

export const defaultFeaturePolicies = (): SubscriberFeaturePolicies =>
  Object.fromEntries(
    subscriberFeatures.map(({ key }): [SubscriberFeatureKey, ISubscriberFeaturePolicy] => [
      key,
      { enabled: true, roles: [], userIds: [] },
    ]),
  ) as SubscriberFeaturePolicies;

/** Invalid stored configuration must be repaired explicitly, never silently replaced. */
export const parseFeaturePolicies = (value?: string): SubscriberFeaturePolicies => {
  const policies = defaultFeaturePolicies();
  if (value === undefined) return policies;
  const parsed = JSON.parse(value);
  if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed))
    throw new Error('Invalid feature configuration.');
  for (const { key } of subscriberFeatures) {
    const policy = parsed[key];
    if (policy === undefined) continue;
    if (
      !policy ||
      typeof policy.enabled !== 'boolean' ||
      !Array.isArray(policy.roles) ||
      !policy.roles.every((role: unknown) => typeof role === 'string') ||
      !Array.isArray(policy.userIds) ||
      !policy.userIds.every(
        (id: unknown) => typeof id === 'number' && Number.isInteger(id) && id > 0,
      )
    )
      throw new Error('Invalid feature configuration.');
    policies[key] = policy;
  }
  return policies;
};

export const featureForPath = (pathname: string): SubscriberFeatureKey | undefined => {
  let normalized = pathname.toLowerCase();
  try {
    normalized = decodeURIComponent(pathname).toLowerCase();
  } catch {
    // Invalid URL escapes cannot match a feature route.
  }
  return subscriberFeatures.find(
    ({ path }) => normalized === path || normalized.startsWith(path + '/'),
  )?.key;
};
