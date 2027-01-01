import styled from 'styled-components';

export const StatusPanel = styled.div`
  max-width: 36rem;
  margin: 2rem auto;
  padding: 1.5rem;
  background: ${(props) => props.theme.css.bkWhite};
  border: 1px solid ${(props) => props.theme.css.dialogBoxBkSecondary};
  border-radius: 0.5em;

  font-size: 1rem;
  line-height: 1.5;
  overflow-wrap: anywhere;

  .status-panel-logo {
    max-width: 14rem;
    width: 100%;
    height: auto;
    margin-bottom: 1rem;
  }

  .status-panel-actions {
    display: flex;
    gap: 0.75rem;
    flex-wrap: wrap;
    align-items: center;
    margin-top: 1.25rem;

    button {
      min-height: 2.75rem;
    }
  }

  button:focus-visible,
  a:focus-visible {
    outline: 2px solid ${(props) => props.theme.css.btnBkPrimary};
    outline-offset: 2px;
  }

  @media (max-width: 500px) {
    margin: 0.75rem;
    padding: 1rem;

    .status-panel-actions {
      flex-direction: column;
      align-items: stretch;

      button {
        width: 100%;
      }
    }
  }
`;
