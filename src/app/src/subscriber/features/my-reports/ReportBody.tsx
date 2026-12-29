import React from 'react';
import styled from 'styled-components';

import { SafeHtml } from '@/shared';

const Body = styled.div`
  /* Report templates emit sibling blocks; defer their layout and paint until nearby.
     Keep the HTML mounted so find-in-page, selection and report anchors still work. */
  @media screen {
    > div,
    > div > div,
    > div > ul,
    > p,
    > ul,
    > section,
    article,
    .article {
      content-visibility: auto;
      contain-intrinsic-block-size: auto 300px;
    }
  }
`;

/** Shared by the editable preview and the AI prompt workbench. */
export const ReportBody = React.memo(({ html }: { html: string }) => (
  <SafeHtml as={Body} className="preview-body" html={html} profile="document" />
));
