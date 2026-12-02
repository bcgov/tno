import styled from 'styled-components';

import { FormPage } from '@/editor/components/formpage';

export const DataLocationList = styled(FormPage)`
  .filter-bar {
    display: flex;
    align-items: center;
    background-color: #f5f5f5;
  }

  div.row {
    cursor: pointer;

    div.column {
      overflow: hidden;
    }
  }

  .table {
    max-height: calc(100% - 120px);
    min-height: 200px;
  }
`;
