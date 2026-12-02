import React from 'react';
import { FaPen, FaTrash } from 'react-icons/fa';
import { Link, useNavigate } from 'react-router';
import { toast } from 'react-toastify';

import { useApiHub, useLiveEvents } from '@/editor/store/hooks';
import {
  Button,
  ButtonVariant,
  Col,
  FieldSize,
  FlexboxTable,
  IconButton,
  ILiveEventModel,
  ILiveSourceModel,
  IPage,
  ITableHookColumn,
  ITableSort,
  LiveEventStatusName,
  MessageTargetKey,
  Modal,
  OptionItem,
  Page,
  Row,
  Select,
  Text,
  useLoadOnChange,
  useModal,
} from '@/shared';
import { dayjs } from '@/shared/utils/date';

import * as styled from './styled';

interface ILiveEventListFilter {
  name: string;
  status: string;
  liveSourceId: string;
  pageIndex: number;
  pageSize: number;
  sort: { id: string; desc: boolean }[];
}

const defaultFilter: ILiveEventListFilter = {
  name: '',
  status: '',
  liveSourceId: '',
  pageIndex: 0,
  pageSize: 20,
  sort: [],
};

const statusOptions = [
  new OptionItem('All statuses', ''),
  ...Object.values(LiveEventStatusName).map((status) => new OptionItem(status, status)),
];

/** Editors schedule live events here, and start and stop them. */
const LiveEventList: React.FC = () => {
  const navigate = useNavigate();
  const api = useLiveEvents();
  const hub = useApiHub();
  const [filter, setFilter] = React.useState<ILiveEventListFilter>(defaultFilter);
  const [page, setPage] = React.useState<IPage<ILiveEventModel>>(
    new Page(0, defaultFilter.pageSize, [], 0),
  );
  const [sources, setSources] = React.useState<ILiveSourceModel[]>([]);
  const [remove, setRemove] = React.useState<ILiveEventModel>();
  const { toggle, isShowing } = useModal();

  useLoadOnChange('live-sources', () =>
    api
      .findLiveSources()
      .then((response) => setSources(response.data))
      .catch(() => {}),
  );

  const sourceOptions = React.useMemo(
    () => [
      new OptionItem('All capture sources', ''),
      ...sources.map((s) => new OptionItem(s.name, `${s.id}`)),
    ],
    [sources],
  );

  const load = React.useCallback(async () => {
    try {
      const response = await api.findLiveEvents({
        name: filter.name || undefined,
        status: filter.status ? [filter.status as LiveEventStatusName] : undefined,
        liveSourceId: filter.liveSourceId ? Number(filter.liveSourceId) : undefined,
        page: filter.pageIndex + 1,
        quantity: filter.pageSize,
        sort: filter.sort.map((s) => `${s.id}${s.desc ? ' desc' : ''}`),
      });
      const result = response.data;
      setPage(new Page(result.page - 1, result.quantity, result.items, result.total));
    } catch {}
  }, [api, filter]);

  useLoadOnChange(filter, load);
  hub.useHubEffect(MessageTargetKey.LiveEventUpdated, load);

  const change = React.useCallback(
    async (event: ILiveEventModel, action: 'start' | 'stop') => {
      try {
        const response =
          action === 'start'
            ? await api.startLiveEvent(event.id)
            : await api.stopLiveEvent(event.id);
        setPage(
          (current) =>
            new Page(
              current.pageIndex,
              current.pageSize,
              current.items.map((e) => (e.id === event.id ? response.data : e)),
              current.total,
            ),
        );
        toast.success(`${event.name} ${action === 'start' ? 'is live' : 'has stopped'}.`);
      } catch {}
    },
    [api],
  );

  const columns: ITableHookColumn<ILiveEventModel>[] = [
    {
      label: 'Name',
      accessor: 'name',
      width: 3,
      cell: (cell) => <Link to={`/live-events/${cell.original.id}`}>{cell.original.name}</Link>,
    },
    {
      label: 'Status',
      accessor: 'status',
      width: 1,
      cell: (cell) => (
        <span className={`status ${cell.original.status.toLowerCase()}`}>
          {cell.original.status}
        </span>
      ),
    },
    {
      label: 'Scheduled',
      accessor: 'scheduledStartOn',
      width: 2,
      cell: (cell) =>
        cell.original.scheduledStartOn
          ? dayjs(cell.original.scheduledStartOn).format('YYYY-MM-DD h:mm a')
          : '',
    },
    {
      label: 'Capture',
      accessor: 'liveSourceName',
      width: 2,
      cell: (cell) => cell.original.liveSourceName,
    },
    {
      label: '',
      accessor: 'id',
      width: 2,
      hAlign: 'right',
      cell: (cell) => {
        const event = cell.original;
        return (
          <div className="event-actions">
            {event.status === LiveEventStatusName.Scheduled && (
              <Button variant={ButtonVariant.success} onClick={() => change(event, 'start')}>
                Start
              </Button>
            )}
            {event.status === LiveEventStatusName.Live && (
              <Button variant={ButtonVariant.danger} onClick={() => change(event, 'stop')}>
                Stop
              </Button>
            )}
            <FaPen
              className="button button-primary clickable"
              title="Edit"
              aria-label={`Edit ${event.name}`}
              onClick={() => navigate(`/live-events/${event.id}`)}
            />
            {event.status === LiveEventStatusName.Live ? (
              <FaTrash className="button disabled" title="Stop the event before deleting it" />
            ) : (
              <FaTrash
                className="button button-error clickable"
                title="Delete"
                aria-label={`Delete ${event.name}`}
                onClick={() => {
                  setRemove(event);
                  toggle();
                }}
              />
            )}
          </div>
        );
      },
    },
  ];

  // Show the requested (server-side) sort on the column headers.
  const sortOrder = filter.sort.map((sort) => ({
    id: sort.id,
    index: columns.findIndex((col) => col.accessor === sort.id),
    sort: sort.id,
    isSorted: true,
    isSortedDesc: sort.desc,
  }));

  return (
    <styled.LiveEvents>
      <Row justifyContent="flex-end">
        <Col flex="1 1 0">
          Live events stream audio from a capture station (e.g. the Legislature) to subscribers,
          with a live transcript and keyword alerts. Start an event when the broadcast begins; audio
          is only recorded and transcribed while the event is live.
        </Col>
        <IconButton
          iconType="plus"
          label="Add live event"
          onClick={() => navigate('/live-events/0')}
        />
      </Row>
      <div className="filter">
        <div className="filter-name">
          <Text
            key={filter.name}
            name="name"
            label="Name"
            width={FieldSize.Stretch}
            defaultValue={filter.name}
            onBlur={(e) => {
              if (e.target.value !== filter.name)
                setFilter({ ...filter, pageIndex: 0, name: e.target.value });
            }}
            onKeyDown={(e) => {
              if (e.key === 'Enter') e.currentTarget.blur();
            }}
          />
        </div>
        <div className="filter-status">
          <Select
            label="Status"
            name="status"
            width={FieldSize.Stretch}
            options={statusOptions}
            value={statusOptions.find((o) => o.value === filter.status) ?? statusOptions[0]}
            isClearable={false}
            onChange={(newValue: any) =>
              setFilter({ ...filter, pageIndex: 0, status: newValue?.value ?? '' })
            }
          />
        </div>
        <div className="filter-source">
          <Select
            label="Capture source"
            name="liveSourceId"
            width={FieldSize.Stretch}
            options={sourceOptions}
            value={sourceOptions.find((o) => o.value === filter.liveSourceId) ?? sourceOptions[0]}
            isClearable={false}
            onChange={(newValue: any) =>
              setFilter({ ...filter, pageIndex: 0, liveSourceId: newValue?.value ?? '' })
            }
          />
        </div>
        <div className="filter-actions">
          <IconButton iconType="search" title="Refresh" onClick={() => load()} />
          <IconButton
            iconType="reset"
            title="Clear filter"
            onClick={() => setFilter(defaultFilter)}
          />
        </div>
      </div>
      <FlexboxTable
        rowId="id"
        data={page.items}
        columns={columns}
        showActive={false}
        showSort
        sortOrder={sortOrder}
        onSortChange={(sort: ITableSort<ILiveEventModel>[]) => {
          const next = sort
            .filter((s) => s.isSorted)
            .map((s) => ({ id: `${s.id}`, desc: !!s.isSortedDesc }));
          if (JSON.stringify(next) !== JSON.stringify(filter.sort))
            setFilter({ ...filter, pageIndex: 0, sort: next });
        }}
        manualPaging
        pageIndex={page.pageIndex}
        pageSize={page.pageSize}
        pageCount={page.pageCount}
        totalItems={page.total}
        onPageChange={(p) => {
          if (p.pageIndex !== filter.pageIndex || p.pageSize !== filter.pageSize)
            setFilter({
              ...filter,
              pageIndex: p.pageIndex,
              pageSize: p.pageSize ?? filter.pageSize,
            });
        }}
      />
      <Modal
        headerText="Confirm Removal"
        body={`Are you sure you wish to delete "${remove?.name ?? ''}" and its transcript?`}
        isShowing={isShowing}
        hide={toggle}
        type="delete"
        confirmText="Yes, Remove It"
        onConfirm={async () => {
          if (!remove) return;
          try {
            await api.deleteLiveEvent(remove);
            load();
            toast.success(`${remove.name} has been deleted.`);
          } catch {
          } finally {
            setRemove(undefined);
            toggle();
          }
        }}
      />
    </styled.LiveEvents>
  );
};

export default LiveEventList;
