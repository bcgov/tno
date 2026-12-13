import styled from 'styled-components';

import { Col } from '@/shared';

export const AIAnalysisPage = styled(Col)`
  .chat {
    display: flex;
    flex-direction: column;
    gap: 1rem;
    padding: 1rem;
    height: calc(100vh - 14rem);
    min-height: 400px;
  }

  .thread {
    flex: 1;
    min-height: 0;
    overflow-y: auto;
    display: flex;
    flex-direction: column;
    gap: 1rem;
    padding: 1rem;
    border: 1px solid ${({ theme }) => theme.css.linePrimaryColor};
    border-radius: 4px;
    background: ${({ theme }) => theme.css.bkWhite};
  }

  .empty {
    color: ${({ theme }) => theme.css.iconGrayColor};
    font-style: italic;
  }

  .message {
    max-width: 85%;
    padding: 0.75rem 1rem;
    border-radius: 4px;
    line-height: 1.6;
    color: ${({ theme }) => theme.css.fPrimaryColor};
    overflow-wrap: anywhere;

    &.user {
      align-self: flex-end;
      white-space: pre-wrap;
      background: ${({ theme }) => theme.css.bkTertiary};
    }

    &.assistant {
      align-self: flex-start;
      border: 1px solid ${({ theme }) => theme.css.linePrimaryColor};
    }

    &.loading {
      border: none;
      display: flex;
      align-items: center;
      gap: 1rem;
      color: ${({ theme }) => theme.css.iconGrayColor};
    }

    p {
      margin: 0 0 0.5rem;
    }

    table {
      border-collapse: collapse;
    }

    th,
    td {
      border: 1px solid ${({ theme }) => theme.css.linePrimaryColor};
      padding: 0.25rem 0.5rem;
      text-align: left;
    }
  }

  .composer {
    display: flex;
    flex-direction: column;
    gap: 0.5rem;

    /* The shared TextArea pads its right side; line it up with the thread and the buttons. */
    .frm-in {
      padding-right: 0;
    }

    textarea {
      width: 100%;
      resize: vertical;
      font-family: inherit;
    }
  }

  .composer-actions {
    display: flex;
    justify-content: flex-end;
    gap: 0.5rem;
  }
`;
