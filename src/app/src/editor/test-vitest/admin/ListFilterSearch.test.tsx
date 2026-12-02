import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { ThemeProvider } from 'styled-components';
import { vi } from 'vitest';

import { NotificationFilter } from '@/editor/features/admin/notifications/NotificationFilter';
import { SourceFilter } from '@/editor/features/admin/sources/SourceFilter';
import { SystemMessageFilter } from '@/editor/features/admin/system-message/SystemMessageFilter';

describe.each(['source', 'notification', 'system message'] as const)('%s list filter', (kind) => {
  it('searches on Enter and click, clears inline, and never submits its parent form', async () => {
    const user = userEvent.setup();
    const search = vi.fn();
    const submit = vi.fn((event) => event.preventDefault());
    render(
      <ThemeProvider theme={{ css: {} }}>
        <form onSubmit={submit}>
          {kind === 'source' && <SourceFilter onFilterChange={search} />}
          {kind === 'notification' && <NotificationFilter onFilterChange={search} />}
          {kind === 'system message' && <SystemMessageFilter onSearch={search} />}
          <button type="submit">Save</button>
        </form>
      </ThemeProvider>,
    );
    const input = screen.getByPlaceholderText('Search by keyword');
    await user.type(input, 'news');
    if (kind === 'system message') expect(search).not.toHaveBeenCalled();
    else expect(search).toHaveBeenLastCalledWith('news');
    search.mockClear();
    await user.keyboard('{Enter}');
    expect(search).toHaveBeenCalledExactlyOnceWith('news');
    search.mockClear();
    await user.click(screen.getByRole('button', { name: 'Search' }));
    expect(search).toHaveBeenCalledExactlyOnceWith('news');
    await user.click(screen.getByRole('button', { name: 'Clear filter' }));
    expect(search).toHaveBeenLastCalledWith('');
    expect(input).toHaveValue('');
    expect(input).toHaveFocus();
    expect(submit).not.toHaveBeenCalled();
  });
});
