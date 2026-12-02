import * as Yup from 'yup';

import { ProductTypeName } from '@/shared';

export const productValidationSchema = Yup.object({
  productType: Yup.string()
    .oneOf(Object.values(ProductTypeName))
    .required('Select a Product Type.'),
  targetProductId: Yup.number()
    .integer()
    .required('Select a Target Product.')
    .when('productType', {
      is: ProductTypeName.EveningOverview,
      then: (schema) => schema.oneOf([0, 1], 'Select a Target Product.'),
      otherwise: (schema) => schema.min(1, 'Select a Target Product.'),
    }),
});
