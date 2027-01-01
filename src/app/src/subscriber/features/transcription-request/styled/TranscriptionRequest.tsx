import styled from 'styled-components';

export const TranscriptionRequest = styled.div`
  .item-details {
    display: grid;
    grid-template-columns: max-content 1fr;
    column-gap: 1rem;
    row-gap: 0.25rem;
    margin: 0 0 1rem 0;

    dt {
      font-weight: bold;
    }

    dd {
      margin: 0;
      min-width: 0;
      overflow-wrap: anywhere;
    }

    @media (max-width: 500px) {
      grid-template-columns: 1fr;

      dd {
        margin-bottom: 0.5rem;
      }
    }
  }
`;
