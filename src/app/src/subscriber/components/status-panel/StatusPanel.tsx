import * as styled from './styled';

export interface IStatusPanelProps {
  /** Rendered as the page heading. */
  title: string;
  /** Show the MMI logo above the heading. */
  showLogo?: boolean;
  /** Announce the body as an alert. */
  isError?: boolean;
  /** Reference to the heading, so the page can move focus to it. */
  headingRef?: React.Ref<HTMLHeadingElement>;
  /** Buttons and links shown below the body. */
  actions?: React.ReactNode;
  /** The body. */
  children?: React.ReactNode;
}

/**
 * Provides a card that shows the status of a page with a heading, a body and actions.
 * @param param0 Component properties
 * @returns Component
 */
export const StatusPanel: React.FC<IStatusPanelProps> = ({
  title,
  showLogo,
  isError,
  headingRef,
  actions,
  children,
}) => {
  return (
    <styled.StatusPanel>
      {showLogo && (
        <img className="status-panel-logo" src="/assets/MMinsights_logo_dark_text.svg" alt="MMI" />
      )}
      <h1 ref={headingRef} tabIndex={-1}>
        {title}
      </h1>
      {isError ? <div role="alert">{children}</div> : <div>{children}</div>}
      {actions && <div className="status-panel-actions">{actions}</div>}
    </styled.StatusPanel>
  );
};
