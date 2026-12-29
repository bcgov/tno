import React from 'react';
import { useParams } from 'react-router';
import { toast } from 'react-toastify';

import { useReports } from '@/subscriber/store/hooks';

import { ReportInstanceView } from './ReportInstanceView';
import { getLinkToken } from './utils';

export interface IReportViewProps {
  // Whether to regenerate the report instance.
  regenerate?: boolean;
}

export const ReportView: React.FC<IReportViewProps> = ({ regenerate = false }) => {
  const [, { generateReport }] = useReports();
  const { id } = useParams();

  const reportId = parseInt(id ?? '');
  const isInstance = () => {
    return window.location.pathname.includes('/report/instances/');
  };
  const [instanceId, setInstanceId] = React.useState(isInstance() ? reportId : 0);
  const [generate, setGenerate] = React.useState(true);

  React.useEffect(() => {
    setInstanceId(isInstance() ? parseInt(id ?? '') : 0);
  }, [id]);

  React.useEffect(() => {
    if (reportId && generate && !isInstance()) {
      generateReport(reportId)
        .then((report) => {
          if (report.instances.length) setInstanceId(report.instances[0].id);
          else toast.error('An unexpected error occurred while generating the report');
        })
        .catch(() => {})
        .finally(() => {
          setGenerate(false);
        });
    }
    // The functions will result in infinite loop.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [reportId]);

  // The token of an emailed report link is in the fragment. It is read from the browser's address
  // once for each instance: the router took its location before the sign-on check put the fragment
  // back, so the router's location can still hold the sign-on callback. The token is passed to the
  // one request that views the instance, and the address bar is left as it is.
  const linkToken = React.useMemo(
    () => (id && isInstance() ? getLinkToken(window.location.hash) : undefined),
    // Only the instance id decides when the token is read again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [id],
  );

  return (
    <ReportInstanceView instanceId={instanceId} regenerate={regenerate} linkToken={linkToken} />
  );
};
