import styled from 'styled-components';

export const SettingList = styled.div`
  width: 100%;
  flex: 1 1 0;
  min-height: 0;
  min-width: 0;
  display: flex;
  justify-content: center;

  > .form-page {
    display: flex;
    flex-direction: column;
    min-height: 0;
    min-width: 0;

    > :not(.settings-results) {
      flex-shrink: 0;
    }
  }

  .history-retention {
    margin: 0.5rem 0 1rem 0;
    padding: 0.5rem;
    border: 1px solid ${(props) => props.theme.css.lightVariantColor};
    border-radius: 0.25rem;

    .purge-counts {
      margin-top: 0.5rem;
    }
  }

  .filter-bar {
    display: flex;
    align-items: center;
    input {
      margin-top: 3.5%;
    }
    button {
      background-color: white;
    }
    background-color: #f5f5f5;
  }

  div.row {
    cursor: pointer;

    div.column {
      overflow: hidden;
    }
  }

  .settings-results {
    display: flex;
    flex: 1 1 0;
    min-height: 0;
    overflow-x: auto;
  }

  .table {
    flex: 1 1 0;
    min-height: 0;
    min-width: 40rem;

    > .box {
      flex: 1 1 0;
      min-height: 0;
    }

    .header {
      flex: none;
      white-space: nowrap;
      overflow-y: auto;
      scrollbar-gutter: stable;
    }

    .rows {
      flex: 1 1 0;
      min-height: 0;
      overflow-y: auto;
      scrollbar-gutter: stable;
    }

    .column {
      min-width: 0;
    }
  }
`;
