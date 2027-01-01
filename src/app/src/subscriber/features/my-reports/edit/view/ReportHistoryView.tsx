import { FaEye, FaRegClock, FaX } from 'react-icons/fa6';

import { Col, Row, SafeHtml } from '@/shared';
import { Button } from '@/subscriber/components/button';
import { formatDate, formatTime } from '@/subscriber/features/utils';
import { useReportsStore } from '@/subscriber/store/slices';

import { useReportEditContext } from '../ReportEditContext';
import * as styled from './styled';

export const ReportHistoryView = () => {
  const [{ reportView }, { storeReportView }] = useReportsStore();
  const { activeInstance } = useReportEditContext();

  if (!reportView || !activeInstance) return null;

  return (
    <styled.ReportHistoryView>
      <div>
        <Row className="report-history-headline" alignItems="first baseline" gap="0.5em">
          <FaEye size={18} />
          <h1>Previous Report</h1>
          <h2>{formatDate(activeInstance.createdOn)}</h2>
          <FaRegClock size={18} />
          <h2>{formatTime(activeInstance.createdOn)}</h2>
          <Button
            variant="info"
            onClick={() => {
              storeReportView(undefined);
            }}
          >
            <FaX />
          </Button>
        </Row>
      </div>
      <Col className="preview-report">
        <SafeHtml className="preview-subject" html={reportView?.subject} profile="document" />
        <SafeHtml className="preview-body" html={reportView?.body} profile="document" />
      </Col>
    </styled.ReportHistoryView>
  );
};
