import React from 'react';

import { contrastTextColor, findKeywordMatches, IKeywordColor } from '@/shared';

export interface IHighlightedTextProps {
  text: string;
  /** The keywords to mark, each in its group's color. */
  keywords: IKeywordColor[];
}

/** Text with each keyword match marked in the color of the keyword's group. */
export const HighlightedText: React.FC<IHighlightedTextProps> = ({ text, keywords }) => {
  const parts = React.useMemo(() => {
    const matches = findKeywordMatches(
      text,
      keywords.map((k) => k.keyword),
    );
    const result: React.ReactNode[] = [];
    let position = 0;
    matches.forEach((match, i) => {
      if (match.start > position) result.push(text.slice(position, match.start));
      const color = keywords.find((k) => k.keyword === match.keyword)?.color;
      result.push(
        <mark
          key={i}
          title={`Matches "${match.keyword}"`}
          style={color ? { background: color, color: contrastTextColor(color) } : undefined}
        >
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
