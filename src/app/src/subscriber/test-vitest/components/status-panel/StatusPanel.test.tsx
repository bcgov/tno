import { render, screen } from '@testing-library/react';
import React from 'react';
import { describe, expect, it } from 'vitest';

import { StatusPanel } from '../../../components/status-panel';
import { TestWrapper } from '../../utils';

const renderPanel = (component: React.ReactNode) => render(<TestWrapper>{component}</TestWrapper>);

describe('StatusPanel', () => {
  it('renders the title as the page heading', () => {
    renderPanel(<StatusPanel title="Request received" />);
    const heading = screen.getByRole('heading', { level: 1, name: 'Request received' });
    expect(heading).toHaveAttribute('tabindex', '-1');
  });

  it('shows the logo only when showLogo is set', () => {
    const { unmount } = renderPanel(<StatusPanel title="Status" />);
    expect(screen.queryByAltText('MMI')).not.toBeInTheDocument();
    unmount();
    renderPanel(<StatusPanel title="Status" showLogo />);
    expect(screen.getByAltText('MMI')).toHaveAttribute(
      'src',
      '/assets/MMinsights_logo_dark_text.svg',
    );
  });

  it('wraps the body in an alert only when isError is set', () => {
    const { unmount } = renderPanel(<StatusPanel title="Status">Body text</StatusPanel>);
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    unmount();
    renderPanel(
      <StatusPanel title="Status" isError>
        Body text
      </StatusPanel>,
    );
    expect(screen.getByRole('alert')).toHaveTextContent('Body text');
  });

  it('renders the actions', () => {
    renderPanel(<StatusPanel title="Status" actions={<button>Continue</button>} />);
    expect(screen.getByRole('button', { name: 'Continue' })).toBeInTheDocument();
  });

  it('forwards headingRef to the heading', () => {
    const ref = React.createRef<HTMLHeadingElement>();
    renderPanel(<StatusPanel title="Status" headingRef={ref} />);
    expect(ref.current).toBe(screen.getByRole('heading', { level: 1 }));
  });
});
