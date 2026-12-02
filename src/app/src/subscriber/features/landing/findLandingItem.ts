import { NavbarOptions, navbarOptions } from '@/subscriber/components/navbar/NavbarItems';

/** Match complete route IDs so abbreviated URLs cannot bypass feature restrictions. */
export const findLandingItem = (id?: string) =>
  id
    ? navbarOptions.find((item) => item.path.split('/').at(-1) === id.toLowerCase())
    : NavbarOptions.home;
