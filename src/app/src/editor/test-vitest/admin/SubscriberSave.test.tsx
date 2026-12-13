import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { Formik } from 'formik';
import { MemoryRouter } from 'react-router';
import { ThemeProvider } from 'styled-components';
import { vi } from 'vitest';

vi.mock('prismjs/components/prism-csharp', () => ({}));
vi.mock('prismjs/components/prism-cshtml', () => ({}));
vi.mock('prismjs/components/prism-json', () => ({}));

const mocks = vi.hoisted(() => ({ save: vi.fn(), storeReportTemplates: vi.fn() }));
vi.mock('@/editor/store/hooks', () => ({ useApp: () => [{ userInfo: { id: 1 } }] }));
vi.mock('@/editor/store/hooks/admin', () => ({
  useProducts: () => [{}, { addProduct: mocks.save }],
  useReports: () => [{}, { addReport: mocks.save }],
  useNotifications: () => [{}, { addNotification: mocks.save }],
}));
vi.mock('@/editor/store/slices', () => ({
  useAdminStore: () => [
    { reportTemplates: [] },
    { storeReportTemplates: mocks.storeReportTemplates },
  ],
}));
vi.mock('react-toastify', () => ({ toast: { success: vi.fn() } }));
vi.mock('@/editor/components/formik', () => ({
  // Keep real Formik submission semantics, omitting unrelated tabs and validation.
  FormikForm: ({ initialValues, onSubmit }: any) => (
    <Formik initialValues={initialValues} onSubmit={onSubmit} enableReinitialize>
      {({ handleSubmit, isSubmitting }) => (
        <form onSubmit={handleSubmit}>
          <button type="submit" disabled={isSubmitting}>
            Save
          </button>
        </form>
      )}
    </Formik>
  ),
}));

const pages = {
  product: () => import('@/editor/features/admin/products/ProductForm'),
  report: () => import('@/editor/features/admin/reports/ReportForm'),
  notification: () => import('@/editor/features/admin/notifications/NotificationForm'),
};

describe.each(['product', 'report', 'notification'] as const)('%s save', (page) => {
  let Component: React.ComponentType;
  beforeAll(async () => {
    Component = (await pages[page]()).default;
  }, 30000);
  it.each([false, true])('waits for the request to settle (failure: %s)', async (fail) => {
    let resolve!: (value: any) => void;
    let reject!: (reason: Error) => void;
    let submitted: any;
    mocks.save.mockImplementation((values) => {
      submitted = values;
      return new Promise((res, rej) => {
        resolve = res;
        reject = rej;
      });
    });
    render(
      <MemoryRouter>
        <ThemeProvider theme={{ css: {} }}>
          <Component />
        </ThemeProvider>
      </MemoryRouter>,
    );
    fireEvent.click(screen.getByText('Save'));
    await waitFor(() => expect(screen.getByText('Save')).toBeDisabled());
    await waitFor(() => expect(submitted).toBeDefined());
    await act(async () => {
      if (fail) reject(new Error('Save failed'));
      else resolve({ ...submitted, id: 1 });
    });
    await waitFor(() => expect(screen.getByText('Save')).toBeEnabled());
  });
});
