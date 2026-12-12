import { css } from 'styled-components';

/** Shared layout for admin forms with a viewport-filling subscribers tab. */
export const subscriberPageLayout = css`
  min-width: 0;

  .form-inputs,
  .form-inputs > div,
  .form-inputs .frm-in,
  .form-inputs .frm-select,
  .form-inputs .rs__control {
    min-width: 0;
    max-width: 100%;
  }

  .form-inputs .field-row > button {
    max-width: 100%;
    height: auto;
    min-height: 40px;

    > div {
      white-space: normal;
    }
  }

  .form-actions {
    flex: none;
    margin-bottom: 1rem;
  }

  .form-action-buttons {
    margin-left: auto;
  }

  &.subscribers-active {
    flex: 1 1 0;
    min-height: 0;

    .form,
    .form > .box,
    .form > .box > form,
    .tabs,
    .tab-container,
    .form-container,
    .subscribers-panel {
      display: flex;
      flex-direction: column;
      flex: 1 1 0;
      min-height: 0;
      min-width: 0;
    }

    .subscribers-panel {
      gap: 1rem;

      > h2 {
        margin: 0;
      }

      .filter-bar {
        flex: none;
      }

      > .grid {
        display: flex;
        flex-direction: column;
        flex: 1 1 0;
        min-height: 0;
        margin: 0;

        > div:first-child {
          flex: 1 1 0;
          min-height: 0;
          overflow: auto;
          scrollbar-gutter: stable;
        }

        .grid-table {
          min-width: 60rem;
        }

        .grid-table:first-child {
          position: sticky;
          top: 0;
          z-index: 1;
          background: white;
        }

        .grid-header {
          white-space: nowrap;
        }

        .grid-column {
          min-width: 0;
          flex-wrap: wrap;
          overflow-wrap: anywhere;

          > .ellipsis,
          > .preferred {
            white-space: normal;
          }
        }

        .grid-pager {
          flex: none;
          flex-wrap: wrap;
        }
      }
    }
  }
`;
