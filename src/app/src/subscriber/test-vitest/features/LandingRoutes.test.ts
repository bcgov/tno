import { featureForPath } from '@/shared/features/subscriberFeatures';
import { NavbarOptions } from '@/subscriber/components/navbar/NavbarItems';
import { findLandingItem } from '@/subscriber/features/landing/findLandingItem';

describe('landing feature routes', () => {
  it.each(['pressgallery', 'eventoftheday', 'eveningoverview'])(
    'only resolves complete %s routes that the feature gate recognizes',
    (id) => {
      expect(findLandingItem(id)).toBeDefined();
      expect(featureForPath(`/landing/${id}`)).toBeDefined();
      expect(findLandingItem(id.toUpperCase())).toBe(findLandingItem(id));
      for (let length = 1; length < id.length; length++) {
        expect(findLandingItem(id.slice(0, length))).toBeUndefined();
      }
    },
  );

  it('preserves home and minister settings routes', () => {
    expect(findLandingItem()).toBe(NavbarOptions.home);
    expect(findLandingItem('settings')).toBe(NavbarOptions.settings);
    expect(findLandingItem('missing')).toBeUndefined();
  });
});
