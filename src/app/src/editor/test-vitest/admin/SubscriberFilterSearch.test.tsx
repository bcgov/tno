import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Form, Formik } from 'formik';
import { ThemeProvider } from 'styled-components';
import { vi } from 'vitest';

import { NotificationFilter } from '@/editor/features/admin/notifications/NotificationFilter';
import { ProductFilter } from '@/editor/features/admin/products/ProductFilter';
import { ReportSubscriberFilter } from '@/editor/features/admin/reports/ReportSubscriberFilter';

describe.each(['product', 'report', 'notification'] as const)('%s subscriber search', (kind) => {
  it('uses the same search action for Enter and the button without saving the form', async () => {
    const user = userEvent.setup();
    const search = vi.fn();
    const save = vi.fn();
    render(
      <ThemeProvider theme={{ css: {} }}>
        <Formik initialValues={{ id: 7 }} onSubmit={save}>
          <Form>
            {kind === 'product' && <ProductFilter productId={7} filter={{}} onSearch={search} />}
            {kind === 'report' && <ReportSubscriberFilter filter={{}} onSearch={search} />}
            {kind === 'notification' && <NotificationFilter notificationId={7} onSearch={search} />}
            <button type="submit">Save</button>
          </Form>
        </Formik>
      </ThemeProvider>,
    );

    await user.type(screen.getByPlaceholderText('Search by keyword'), 'alice');
    await user.keyboard('{Enter}');
    expect(search).toHaveBeenCalledTimes(1);
    expect(search.mock.calls[0][0]).toEqual(
      kind === 'notification' ? 'alice' : expect.objectContaining({ keyword: 'alice' }),
    );
    expect(save).not.toHaveBeenCalled();

    await user.click(screen.getByRole('button', { name: 'Search' }));
    expect(search).toHaveBeenCalledTimes(2);
    expect(search.mock.calls[1]).toEqual(search.mock.calls[0]);
    expect(save).not.toHaveBeenCalled();

    await user.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(save).toHaveBeenCalledTimes(1));
  });
});
