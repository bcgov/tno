import React from 'react';

import { findKeywordMatches } from '@/shared';

export interface IHighlightedTextProps {
  text: string;
  keywords: string[];
}

/** Text with each keyword match marked. */
export const HighlightedText: React.FC<IHighlightedTextProps> = ({ text, keywords }) => {
  const parts = React.useMemo(() => {
    const matches = findKeywordMatches(text, keywords);
    const result: React.ReactNode[] = [];
    let position = 0;
    matches.forEach((match, i) => {
      if (match.start > position) result.push(text.slice(position, match.start));
      result.push(
        <mark key={i} title={`Matches "${match.keyword}"`}>
          {text.slice(match.start, match.end)}
        </mark>,
      );
      position = match.end;
    });
    if (position < text.length) result.push(text.slice(position));
    return result;
  }, [keywords, text]);

  return <>{parts}</>;
};
