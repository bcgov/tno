import styled from 'styled-components';

export const FilterList = styled.div`
  display: flex;
  width: 100%;
  container-type: inline-size;

  .filter-bar {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    padding: 0.5rem;
    background-color: #f5f5f5;

    > .frm-in:first-child {
      justify-self: center;
    }

    > span {
      grid-column: 1 / -1;
      justify-self: end;
    }
  }

  .filter-bar > .frm-in:has(.filter-ai-model) {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    justify-self: end;
    gap: 1rem;
    width: 40rem;
    max-width: 100%;

    > label {
      display: inline-flex;
      align-items: center;
      gap: 0.35rem;
      flex: 0 0 auto;
      white-space: nowrap;
      margin: 0;
    }

    > div:first-of-type {
      flex: 1 1 10rem;
      min-width: 0;
    }
  }

  @container (min-width: 82rem) {
    .filter-bar {
      grid-template-columns: minmax(0, 1fr) 24rem minmax(0, 1fr);

      > .frm-in:first-child {
        grid-column: 2;
      }

      > .frm-in:has(.filter-ai-model) {
        grid-column: 3;
      }
    }
  }

  div.row {
    cursor: pointer;

    div.column {
      overflow: hidden;
    }
  }

  .keyword-cell {
    display: flex;
    align-items: center;
    position: relative;

    .clipboard-icon {
      opacity: 0;
      transition: opacity 0.1s ease;
      cursor: pointer;
      margin-left: 0.5rem;
    }

    &:hover .clipboard-icon {
      opacity: 1;
    }
  }

  .grid {
    min-height: 200px;

    /* The rows scroll within the viewable area; the header and pager stay in place. Both reserve
       the scrollbar's gutter so the columns stay aligned. */
    > div > .grid-table:nth-child(1) {
      overflow-y: hidden;
      scrollbar-gutter: stable;
    }

    /* The rows fill the rest of the viewable area, however many there are, and scroll when they
       do not fit. Every row is the same compact height (text plus 0.25rem above and below, as in
       FlexboxTable); the border separates rows, and each cell centres its content. */
    > div > .grid-table:nth-child(2) {
      height: var(--grid-body-height, calc(100vh - 470px));
      overflow-y: auto;
      overflow-x: hidden;
      scrollbar-gutter: stable;
      align-content: start;
      grid-auto-rows: 2rem;
      row-gap: 0;

      > .grid-column {
        padding-top: 0;
        padding-bottom: 0;
        align-items: center;
        min-width: 0;
      }

      /* tno-core's Link pads 8px on every side, which made rows taller and indented the name. */
      .link {
        padding: 0;
      }
    }

    .grid-column {
      overflow: hidden;

      &:nth-child(5n + 5) {
        justify-content: center;
      }
    }
  }
`;
