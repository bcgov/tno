import React from 'react';
import AsyncCreatableSelect from 'react-select/async-creatable';

/** A user found by the search, or an email typed by the user. */
export interface IUserSearchOption {
  label: string;
  value: string;
  userId?: number;
  email?: string;
}

/** A user the search returns. */
export interface IUserSearchResult {
  userId: number;
  username?: string;
  displayName?: string;
  email?: string;
}

export interface IUserSearchSelectProps {
  name: string;
  /** Search the server for up to a page of users matching the keyword (empty for the first page). */
  search: (keyword: string) => Promise<IUserSearchResult[]>;
  /** A user was picked, or an email typed and confirmed. */
  onSelect: (option: IUserSearchOption) => void;
  /** Users not offered, e.g. those already subscribed. */
  excludeUserIds?: number[];
  /** Allow an email that the search did not find to be typed and used. */
  allowEmail?: boolean;
  placeholder?: string;
  'aria-label'?: string;
  isDisabled?: boolean;
  /** Milliseconds to wait after typing stops before searching. */
  delay?: number;
}

const isEmail = (value: string) => /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value.trim());

const toLabel = (user: IUserSearchResult) => {
  const name = user.displayName || user.username || user.email || `${user.userId}`;
  return user.email && user.email !== name ? `${name} (${user.email})` : name;
};

/**
 * An auto-complete that searches users on the server as the user types (debounced), so it never
 * loads every user. Optionally accepts a typed email the search did not find.
 */
export const UserSearchSelect: React.FC<IUserSearchSelectProps> = ({
  name,
  search,
  onSelect,
  excludeUserIds = [],
  allowEmail = false,
  placeholder = 'Search for a user',
  'aria-label': ariaLabel,
  isDisabled,
  delay = 300,
}) => {
  const timer = React.useRef<ReturnType<typeof setTimeout>>(undefined);
  const exclude = React.useRef(excludeUserIds);
  exclude.current = excludeUserIds;

  React.useEffect(() => () => clearTimeout(timer.current), []);

  const loadOptions = React.useCallback(
    (input: string) =>
      new Promise<IUserSearchOption[]>((resolve) => {
        clearTimeout(timer.current);
        timer.current = setTimeout(async () => {
          try {
            const users = await search(input.trim());
            resolve(
              users
                .filter((u) => !exclude.current.includes(u.userId))
                .map((u) => ({
                  label: toLabel(u),
                  value: `${u.userId}`,
                  userId: u.userId,
                  email: u.email,
                })),
            );
          } catch {
            // The caller reports the failure; the menu shows no options.
            resolve([]);
          }
        }, delay);
      }),
    [delay, search],
  );

  return (
    <div className="frm-in user-search">
      <AsyncCreatableSelect<IUserSearchOption, false>
        name={name}
        aria-label={ariaLabel ?? placeholder}
        classNamePrefix="rs"
        placeholder={placeholder}
        value={null}
        isDisabled={isDisabled}
        cacheOptions={false}
        defaultOptions={false}
        loadOptions={loadOptions}
        menuPortalTarget={document.body}
        styles={{ menuPortal: (base) => ({ ...base, zIndex: 9999 }) }}
        noOptionsMessage={({ inputValue }) =>
          inputValue ? 'No matching users' : 'Type a name or email'
        }
        isValidNewOption={(input, _value, options) =>
          allowEmail &&
          isEmail(input) &&
          !options.some((o) => 'email' in o && o.email === input.trim())
        }
        formatCreateLabel={(input) => `Add ${input.trim()}`}
        onCreateOption={(input) =>
          onSelect({ label: input.trim(), value: input.trim(), email: input.trim() })
        }
        onChange={(option) => {
          if (option) onSelect(option);
        }}
      />
    </div>
  );
};
