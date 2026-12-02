import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { Formik } from 'formik';
import React from 'react';
import { MemoryRouter } from 'react-router';
import { ThemeProvider } from 'styled-components';
import { vi } from 'vitest';

vi.mock('prismjs/components/prism-csharp', () => ({}));
vi.mock('prismjs/components/prism-cshtml', () => ({}));
vi.mock('prismjs/components/prism-json', () => ({}));

const mocks = vi.hoisted(() => ({ save: vi.fn(), reports: vi.fn().mockResolvedValue([]) }));
vi.mock('@/editor/store/hooks/admin', () => ({
  useUsers: () => [{}, { addUser: mocks.save }],
  useReports: () => [{}, { findReports: mocks.reports }],
}));
vi.mock('@/editor/store/hooks', () => ({}));
vi.mock('@/editor/store/slices', () => ({}));
vi.mock('react-toastify', () => ({ toast: { success: vi.fn() } }));
vi.mock('@/editor/components/formik', () => ({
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

describe('user save', () => {
  let UserForm: React.ComponentType;
  beforeAll(async () => {
    UserForm = (await import('@/editor/features/admin/users/UserForm')).default;
  }, 30000);
  it.each([false, true])(
    'keeps Save disabled until the request finishes (failure: %s)',
    async (fail) => {
      let resolve!: (value: any) => void;
      let reject!: (reason: Error) => void;
      let submitted: any;
      mocks.save.mockReset().mockImplementation((values) => {
        submitted = values;
        return new Promise((res, rej) => {
          resolve = res;
          reject = rej;
        });
      });
      render(
        <MemoryRouter>
          <ThemeProvider theme={{ css: {} }}>
            <UserForm />
          </ThemeProvider>
        </MemoryRouter>,
      );
      fireEvent.click(screen.getByText('Save'));
      await waitFor(() => expect(screen.getByText('Save')).toBeDisabled());
      fireEvent.click(screen.getByText('Save'));
      expect(mocks.save).toHaveBeenCalledTimes(1);
      await act(async () => {
        if (fail) reject(new Error('Save failed'));
        else resolve({ ...submitted, id: 1 });
      });
      await waitFor(() => expect(screen.getByText('Save')).toBeEnabled());
    },
  );
});
