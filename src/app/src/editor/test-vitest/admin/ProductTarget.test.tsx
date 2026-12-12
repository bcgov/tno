import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { Form, Formik } from 'formik';
import { ThemeProvider } from 'styled-components';
import { vi } from 'vitest';

import { defaultProduct } from '@/editor/features/admin/products/constants';
import { ProductDetailsForm } from '@/editor/features/admin/products/ProductDetailsForm';
import { productValidationSchema } from '@/editor/features/admin/products/productValidationSchema';
import { ProductTypeName } from '@/shared';

vi.mock('@/editor/store/hooks/admin', () => ({
  useReports: () => [{}, { findAllReportsHeadersOnly: async () => [{ id: 846, name: 'IRR' }] }],
  useNotifications: () => [
    {},
    { findNotifications: async () => [{ id: 20, name: 'Notification' }] },
  ],
  useAVOverviewTemplates: () => [{ findAllAVOverview: async () => [] }],
}));

const view = (subscribers: any[] = [], targetProductId = 846) => {
  const save = vi.fn();
  render(
    <ThemeProvider theme={{ css: {} }}>
      <Formik
        initialValues={{ ...defaultProduct, name: 'Product', targetProductId, subscribers }}
        validationSchema={productValidationSchema}
        onSubmit={save}
      >
        <Form>
          <ProductDetailsForm />
          <button type="submit">Save</button>
        </Form>
      </Formik>
    </ThemeProvider>,
  );
  return save;
};

describe('product target protections', () => {
  it('locks both selectors for existing subscribers, including pending requests', async () => {
    view([{ userId: 323, status: 'RequestSubscription', isSubscribed: false }]);
    await screen.findByText('IRR - [undefined]');
    expect(screen.getByLabelText(/Product Type/)).toBeDisabled();
    expect(screen.getByLabelText(/Target Product/)).toBeDisabled();
  });

  it('blocks saving without a target and displays its validation error', async () => {
    const save = view([], 0);
    fireEvent.submit(screen.getByText('Save').closest('form')!);
    await screen.findByText('Select a Target Product.');
    expect(save).not.toHaveBeenCalled();
  });

  it('clears the previous target when the product type changes', async () => {
    const save = view();
    await screen.findByText('IRR - [undefined]');
    fireEvent.keyDown(screen.getByLabelText(/Product Type/), { key: 'ArrowDown' });
    fireEvent.click(await screen.findByText('Notification'));
    fireEvent.submit(screen.getByText('Save').closest('form')!);
    await waitFor(() => expect(screen.getByText('Select a Target Product.')).toBeInTheDocument());
    expect(save).not.toHaveBeenCalled();
  });

  it('accepts the valid zero-valued weekday overview target', async () => {
    await expect(
      productValidationSchema.validate({
        productType: ProductTypeName.EveningOverview,
        targetProductId: 0,
      }),
    ).resolves.toBeDefined();
  });
});
