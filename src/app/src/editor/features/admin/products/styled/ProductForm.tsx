import styled from 'styled-components';

import { FormPage } from '@/editor/components/formpage';
import { subscriberPageLayout } from '@/editor/components/formpage/subscriberPageLayout';

export const ProductForm = styled(FormPage)`
  ${subscriberPageLayout}

  display: flex;
  flex-direction: column;

  .back-button {
    align-self: start;
  }
  align-items: center;

  .form {
    width: 100%;
  }

  .preferred {
    padding: 0 0.5rem;
    border-radius: 0.5rem;
    background: ${(props) => props.theme.css.lightAccentColor};
  }
`;
