import styled from 'styled-components';

import { FormPage } from '@/editor/components/formpage';

export const LiveSources = styled(FormPage)`
  .back-button {
    align-self: start;
  }

  .ingest-key {
    border: 1px solid #fcba19;
    background: #fff8e1;
    padding: 0.75rem;
    border-radius: 4px;
    max-width: 50rem;

    code {
      display: block;
      word-break: break-all;
      font-size: 1rem;
      margin: 0.5rem 0;
    }
  }
`;
