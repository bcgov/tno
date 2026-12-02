/**
 * Live Events keyword matching, the same rules as the API's LiveKeywordMatcher:
 * case- and accent-insensitive, punctuation ignored, whole words or phrases only, no stemming.
 * Both are tested against src/libs/core/Live/keyword-match-vectors.json.
 */

/** A keyword found in text, with where it is in the original text. */
export interface IKeywordMatch {
  /** The keyword as the user entered it. */
  keyword: string;
  /** Where the match starts in the original text. */
  start: number;
  /** Where the match ends (exclusive) in the original text. */
  end: number;
}

const isLetterOrDigit = (c: string) => /[\p{L}\p{N}]/u.test(c);

/** The words of the text, normalized (lower case, accents removed), with their positions in the original text. */
const tokenize = (text: string) => {
  const words: { word: string; start: number; end: number }[] = [];
  let word = '';
  let start = -1;
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (isLetterOrDigit(c)) {
      if (start < 0) start = i;
      word += c;
    } else {
      // Combining marks inside a word (decomposed accents) are part of it.
      if (start >= 0 && /\p{M}/u.test(c)) {
        word += c;
        continue;
      }
      if (start >= 0) words.push({ word: normalizeWord(word), start, end: i });
      word = '';
      start = -1;
    }
  }
  if (start >= 0) words.push({ word: normalizeWord(word), start, end: text.length });
  return words;
};

const normalizeWord = (word: string) => word.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();

/** The normalized words of a keyword. */
export const keywordWords = (keyword: string) => tokenize(keyword).map((w) => w.word);

/** Whether the words starting at 'index' are the keyword's words. */
const matchesAt = (words: { word: string }[], keyword: string[], index: number) =>
  keyword.every((w, j) => words[index + j].word === w);

/**
 * Find every occurrence of the keywords in the text.
 * @param text The text to search.
 * @param keywords The keywords (words or phrases).
 * @returns The matches, in the order they appear; overlapping matches keep the first.
 */
export const findKeywordMatches = (text: string, keywords: string[]): IKeywordMatch[] => {
  const words = tokenize(text ?? '');
  const terms = keywords
    .map((keyword) => ({ keyword, words: keywordWords(keyword) }))
    .filter((t) => t.words.length > 0);
  const matches: IKeywordMatch[] = [];
  let i = 0;
  while (i < words.length) {
    let matched: IKeywordMatch | undefined;
    let length = 0;
    for (const term of terms) {
      if (i + term.words.length > words.length) continue;
      if (matchesAt(words, term.words, i)) {
        matched = {
          keyword: term.keyword,
          start: words[i].start,
          end: words[i + term.words.length - 1].end,
        };
        length = term.words.length;
        break;
      }
    }
    if (matched) {
      matches.push(matched);
      i += length;
    } else i++;
  }
  return matches;
};

/**
 * The first keyword, in the order given, that is in the text.
 * @param text The text to search.
 * @param keywords The keywords (words or phrases).
 * @returns The matching keyword as entered, or undefined.
 */
export const findFirstKeyword = (text: string, keywords: string[]) =>
  keywords.find((keyword) => findKeywordMatches(text, [keyword]).length > 0);
