import { getIn, useFormikContext } from 'formik';
import { FaXmark } from 'react-icons/fa6';
import styled from 'styled-components';

import { FormikText, type IFormikTextProps } from '@/shared';

const ClearableDateTime = styled.div`
  /* The input row; the clear button sits in the input's right padding, after the picker icon. */
  .frm-in > div:has(> input.txt) {
    position: relative;
  }

  input.txt {
    padding-right: 2.25rem;
  }

  .clear-value {
    position: absolute;
    top: 50%;
    right: 0.35rem;
    transform: translateY(-50%);
    width: 1.75rem;
    height: 1.75rem;
    display: flex;
    align-items: center;
    justify-content: center;
    padding: 0;
    border: 0;
    border-radius: 0.2rem;
    background: transparent;
    color: ${(props) => props.theme.css.primaryColor};
    cursor: pointer;

    &:hover {
      background: ${(props) => props.theme.css.tableEvenRow};
    }

    &:focus-visible {
      outline: 2px solid currentColor;
      outline-offset: -2px;
    }
  }
`;

export interface IFormikClearableDateTimeProps extends Omit<IFormikTextProps, 'type' | 'children'> {
  /** Formik field name; the value is a datetime-local string, '' when cleared. */
  name: string;
}

/** An optional Formik datetime-local input with a clear button inside it, shown when it has a value. */
export const FormikClearableDateTime = ({
  name,
  label,
  disabled,
  ...rest
}: IFormikClearableDateTimeProps) => {
  const { values, setFieldValue, setFieldTouched, isSubmitting } =
    useFormikContext<Record<string, unknown>>();
  const value: string = getIn(values, name) ?? '';
  const id = rest.id ?? `txt-${name}`;

  return (
    <ClearableDateTime>
      <FormikText
        {...rest}
        id={id}
        name={name}
        label={label}
        type="datetime-local"
        disabled={disabled}
      >
        {!!value && !disabled && !isSubmitting && (
          <button
            className="clear-value"
            type="button"
            aria-label={`Clear ${label ?? 'date'}`}
            title={`Clear ${label ?? 'date'}`}
            onClick={async () => {
              await setFieldValue(name, '');
              setFieldTouched(name, true, false);
              document.getElementById(id)?.focus();
            }}
          >
            <FaXmark aria-hidden="true" />
          </button>
        )}
      </FormikText>
    </ClearableDateTime>
  );
};
