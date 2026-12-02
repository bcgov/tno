import React from 'react';
import { useNavigate } from 'react-router';

import { useLiveSources } from '@/editor/store/hooks';
import {
  CellCheckbox,
  Col,
  FlexboxTable,
  IconButton,
  ILiveSourceModel,
  ITableHookColumn,
  Row,
  useLoadOnChange,
} from '@/shared';
import { dayjs } from '@/shared/utils/date';

import * as styled from './styled';

const columns: ITableHookColumn<ILiveSourceModel>[] = [
  { label: 'Name', accessor: 'name', width: 3, cell: (cell) => cell.original.name },
  { label: 'Language', accessor: 'language', width: 1, cell: (cell) => cell.original.language },
  {
    label: 'Last audio',
    accessor: 'lastAudioOn',
    width: 2,
    cell: (cell) =>
      cell.original.lastAudioOn
        ? dayjs(cell.original.lastAudioOn).format('YYYY-MM-DD h:mm:ss a')
        : 'Never',
  },
  {
    label: 'Enabled',
    accessor: 'isEnabled',
    width: 1,
    hAlign: 'center',
    cell: (cell) => <CellCheckbox checked={cell.original.isEnabled} />,
  },
];

/** The capture stations (e.g. a Mac Mini at the Legislature) that stream live audio. */
const LiveSourceList: React.FC = () => {
  const navigate = useNavigate();
  const api = useLiveSources();
  const [items, setItems] = React.useState<ILiveSourceModel[]>([]);

  useLoadOnChange('live-sources', () =>
    api
      .findLiveSources()
      .then((response) => setItems(response.data))
      .catch(() => {}),
  );

  return (
    <styled.LiveSources>
      <Row justifyContent="flex-end">
        <Col flex="1 1 0">
          Live sources are the capture stations that stream audio for Live Events. Each has its own
          ingest key, which the station sends with every upload.
        </Col>
        <IconButton
          iconType="plus"
          label="Add live source"
          onClick={() => navigate('/admin/live-sources/0')}
        />
      </Row>
      <FlexboxTable
        rowId="id"
        data={items}
        columns={columns}
        showSort={true}
        onRowClick={(row) => navigate(`${row.original.id}`)}
        pagingEnabled={false}
      />
    </styled.LiveSources>
  );
};

export default LiveSourceList;
