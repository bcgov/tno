import React from 'react';

/**
 * Runs 'load' when the component mounts and each time 'key' changes (compared as JSON), but not
 * twice for the same key: React StrictMode runs effects twice in development, which would
 * otherwise send every request twice.
 * @param key The value that, when it changes, requires loading again (e.g. an id or a filter).
 * @param load The function that loads the data.
 */
export const useLoadOnChange = (key: unknown, load: () => unknown) => {
  const loaded = React.useRef<string | undefined>(undefined);
  const value = JSON.stringify(key ?? null);

  React.useEffect(() => {
    if (loaded.current === value) return;
    loaded.current = value;
    load();
    // Only when the key changes; 'load' is recreated with the values the key describes.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [value]);
};
