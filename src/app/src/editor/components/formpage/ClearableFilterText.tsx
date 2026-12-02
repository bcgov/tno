import { FaXmark } from 'react-icons/fa6';
import styled from 'styled-components';

import { IconButton, Text, type ITextProps } from '@/shared';

const FilterText = styled(Text)`
  width: 24rem;
  max-width: 100%;
  padding-right: 0;

  > div:first-of-type {
    position: relative;
    display: grid;
    grid-template-columns: minmax(0, 1fr) 3rem;
    border: 1px solid #606060;
    border-radius: 0.25rem;

    &:focus-within {
      outline: 2px solid ${(props) => props.theme.css.primaryColor};
      outline-offset: 2px;
    }
  }

  input.txt {
    min-width: 0;
    padding-right: 2.5rem;
    border: 0;
    border-radius: 0.25rem 0 0 0.25rem;
    outline: none;
  }

  .search-filter {
    grid-column: 2;
    height: auto;
    min-height: 38px;
    padding: 0;
    border: 0;
    border-left: 1px solid #606060;
    border-radius: 0 0.25rem 0.25rem 0;

    > div {
      justify-content: center;
    }
  }

  .clear-filter {
    position: absolute;
    inset: 0.25rem 3.25rem 0.25rem auto;
    width: 2rem;
    display: flex;
    align-items: center;
    justify-content: center;
    padding: 0;
    border: 0;
    border-radius: 0.2rem;
    background: transparent;
    color: ${(props) => props.theme.css.primaryColor};
    cursor: pointer;

    &:hover:not(:disabled) {
      background: ${(props) => props.theme.css.tableEvenRow};
    }

    &:focus-visible {
      outline: 2px solid currentColor;
      outline-offset: -2px;
    }

    &:disabled {
      cursor: default;
      opacity: 0.5;
    }
  }
`;

interface IClearableFilterTextProps extends Omit<ITextProps, 'children' | 'onKeyDown' | 'onKeyUp'> {
  onClear: () => void;
  onSearch: () => void;
}

/** A joined search control that keeps filtering separate from the surrounding form submission. */
export const ClearableFilterText = ({ onClear, onSearch, ...props }: IClearableFilterTextProps) => (
  <FilterText
    {...props}
    onKeyDown={(event) => {
      if (event.key === 'Enter') {
        event.preventDefault();
        event.stopPropagation();
        if (!event.nativeEvent.isComposing && !event.repeat) onSearch();
      }
    }}
  >
    <button
      className="clear-filter"
      type="button"
      aria-label="Clear filter"
      title="Clear filter"
      disabled={props.disabled}
      onClick={(event) => {
        onClear();
        event.currentTarget.parentElement?.querySelector('input')?.focus();
      }}
    >
      <FaXmark aria-hidden="true" />
    </button>
    <IconButton
      className="search-filter"
      iconType="search"
      type="button"
      aria-label="Search"
      title="Search"
      disabled={props.disabled}
      onClick={onSearch}
    />
  </FilterText>
);
