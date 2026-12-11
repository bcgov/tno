import styled from 'styled-components';

import { FormPage } from '@/editor/components/formpage';

export const LiveEvents = styled(FormPage)`
  .filter {
    display: flex;
    align-items: flex-end;
    gap: 0.5rem;
    margin-bottom: 0.5rem;

    & > div {
      min-width: 0;
    }

    .frm-in {
      padding-bottom: 0;
      margin-bottom: 0;
      width: 100%;
    }

    .filter-name {
      flex: 1 1 16rem;
      max-width: 24rem;
    }

    .filter-status {
      flex: 0 1 11rem;
    }

    .filter-source {
      flex: 1 1 14rem;
      max-width: 20rem;
    }

    .filter-actions {
      display: flex;
      gap: 0.25rem;
      flex: 0 0 auto;
    }

    @media (max-width: 900px) {
      flex-wrap: wrap;
    }
  }

  .status {
    font-weight: 600;

    &.live {
      color: #d8292f;
    }
  }

  .event-actions {
    display: flex;
    align-items: center;
    gap: 0.75rem;

    svg.button {
      width: 1rem;
      height: 1rem;
      cursor: pointer;
    }

    svg.disabled {
      color: #b0b0b0;
      cursor: not-allowed;
    }
  }

  .transcript {
    max-height: 60vh;
    overflow-y: auto;
    border: 1px solid #ddd;
    border-radius: 4px;
    padding: 0.5rem;
    background: #fff;
    width: 100%;

    .line {
      padding: 0.15rem 0;
    }

    .time {
      color: #6b6b6b;
      font-size: 0.8rem;
      margin-right: 0.5rem;
    }

    /* The line still being recognized; it is replaced when the final line arrives. */
    .line.interim {
      font-style: italic;
      color: #6b6b6b;
    }
  }

  .following {
    color: #6b6b6b;
    font-size: 0.875rem;
  }

  .return-to-live {
    padding: 0.2rem 0.75rem;
    border: 0;
    border-radius: 999px;
    background: ${(props) => props.theme.css.primaryColor};
    color: #fff;
    font: inherit;
    cursor: pointer;

    &:focus-visible {
      outline: 2px solid ${(props) => props.theme.css.primaryColor};
      outline-offset: 2px;
    }
  }

  .back-button {
    align-self: start;
  }

  .page-header {
    width: 100%;
  }

  .keyword-groups {
    width: 100%;

    .empty {
      color: #6b6b6b;
    }

    .owner {
      margin-top: 1rem;

      h3 {
        display: flex;
        align-items: baseline;
        gap: 0.5rem;
        margin: 0 0 0.5rem;
        font-size: 1.1rem;
        border-bottom: 1px solid #ddd;
        padding-bottom: 0.25rem;

        .email {
          font-weight: normal;
          color: #6b6b6b;
          font-size: 0.9rem;
        }

        .count {
          margin-left: auto;
          font-weight: normal;
          font-size: 0.85rem;
          color: #6b6b6b;
        }
      }
    }

    .group {
      border: 1px solid #ddd;
      border-radius: 4px;
      padding: 0.5rem 0.75rem;
      margin-bottom: 0.5rem;
      background: #fff;

      &.off .group-name,
      &.off .keywords {
        opacity: 0.6;
      }
    }

    .group-header {
      display: flex;
      align-items: center;
      gap: 0.5rem;

      .frm-in {
        padding-bottom: 0;
      }

      .group-name {
        font-weight: 600;
      }

      .group-actions {
        margin-left: auto;
        display: flex;
        align-items: center;
        gap: 0.75rem;

        svg {
          width: 1rem;
          height: 1rem;
          cursor: pointer;
        }
      }
    }

    .group-toggle {
      cursor: pointer;
      color: #003366;
    }

    .keywords {
      display: flex;
      flex-wrap: wrap;
      gap: 0.25rem;
      margin: 0.35rem 0;

      .keyword {
        background: #e8eef6;
        border-radius: 0.75rem;
        padding: 0 0.6rem;
        font-size: 0.9rem;
      }
    }

    .group-edit {
      display: flex;
      flex-direction: column;
      gap: 0.25rem;
      margin: 0.35rem 0;
      max-width: 40rem;

      .color-field {
        display: flex;
        align-items: center;
        gap: 0.5rem;

        input[type='color'] {
          width: 3rem;
          height: 2rem;
          padding: 0.1rem;
          border: 1px solid #ccc;
          border-radius: 4px;
          background: #fff;
          cursor: pointer;
        }
      }

      textarea {
        font-family: inherit;
        font-size: 1rem;
        padding: 0.35rem;
      }

      .edit-actions {
        display: flex;
        gap: 0.5rem;
      }
    }

    .subscribers {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 0.35rem;

      .label {
        font-weight: 600;
      }

      .none {
        color: #6b6b6b;
      }

      .subscriber {
        display: inline-flex;
        align-items: center;
        gap: 0.25rem;
        border: 1px solid #ccc;
        border-radius: 0.75rem;
        padding: 0 0.5rem;

        .remove {
          cursor: pointer;
          color: #d8292f;
          width: 0.75rem;
          height: 0.75rem;
        }
      }

      .add {
        display: inline-flex;
        align-items: center;
        gap: 0.25rem;
        margin-left: auto;
        min-width: 20rem;

        .user-search {
          width: 100%;
        }

        .frm-in {
          padding-bottom: 0;
        }
      }
    }
  }
`;
