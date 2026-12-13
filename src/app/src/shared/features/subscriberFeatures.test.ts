import { describe, expect, it } from 'vitest';

import { defaultFeaturePolicies, featureForPath, parseFeaturePolicies } from './subscriberFeatures';

describe('subscriber feature configuration', () => {
  it('preserves existing availability until configured', () => {
    expect(Object.values(defaultFeaturePolicies())).toHaveLength(5);
    expect(parseFeaturePolicies()).toEqual(defaultFeaturePolicies());
    expect(parseFeaturePolicies('{}')).toEqual(defaultFeaturePolicies());
  });
  it.each(['null', '[]', 'invalid', '{"liveEvents":{"enabled":true,"roles":[],"userIds":["1"]}}'])(
    'rejects invalid configuration instead of overwriting it: %s',
    (value) => {
      expect(() => parseFeaturePolicies(value)).toThrow();
    },
  );
  it('retains disabled state and combined access lists', () => {
    const policies = defaultFeaturePolicies();
    policies.liveEvents = { enabled: false, roles: ['subscriber'], userIds: [1, 2] };
    expect(parseFeaturePolicies(JSON.stringify(policies))).toEqual(policies);
  });
  it('covers direct links to feature details without affecting unrelated pages', () => {
    expect(featureForPath('/live-events/12')).toBe('liveEvents');
    expect(featureForPath('/LIVE-EVENTS/12')).toBe('liveEvents');
    expect(featureForPath('/l%69ve-events')).toBe('liveEvents');
    expect(featureForPath('/landing/pressgallery')).toBe('pressGallery');
    expect(featureForPath('/landing/eventoftheday')).toBe('amAnalysis');
    expect(featureForPath('/landing/eveningoverview')).toBe('eveningOverview');
    expect(featureForPath('/ai')).toBe('aiAnalysis');
    expect(featureForPath('/landing/home')).toBeUndefined();
    expect(featureForPath('/ai-other')).toBeUndefined();
  });
});
