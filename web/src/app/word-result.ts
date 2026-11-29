import { Segment } from './anagram-search.service';

/** One word from /api/words, ready to show. */
export interface FoundWord {
  /** Letters only, without the joker parentheses; used for sorting and tracking. */
  word: string;
  score: number | null;
  /** Runs of letters; `extra` marks letters played with a joker. */
  segments: Segment[];
}

/**
 * Reads a `word` event. The API marks jokers with parentheses, e.g. CA(S)A, and sends
 * the score alongside: JSON {"word": "CA(S)A", "score": 7}. A plain string is accepted too.
 */
export function parseFoundWord(data: string): FoundWord {
  let text = data;
  let score: number | null = null;
  if (data.startsWith('{')) {
    const o = JSON.parse(data) as { word: string; score?: number; value?: number };
    text = o.word;
    score = o.score ?? o.value ?? null;
  }

  const segments: Segment[] = [];
  let word = '';
  let joker = false;
  for (const c of text) {
    if (c === '(') { joker = true; continue; }
    if (c === ')') { joker = false; continue; }
    word += c;
    const last = segments[segments.length - 1];
    if (last && last.extra === joker) last.text += c;
    else segments.push({ text: c, extra: joker });
  }
  return { word, score, segments };
}

const collator = new Intl.Collator('ro');

export function byWord(a: FoundWord, b: FoundWord): number {
  return collator.compare(a.word, b.word);
}

/** Highest score first, then alphabetically. */
export function byScore(a: FoundWord, b: FoundWord): number {
  return (b.score ?? -1) - (a.score ?? -1) || byWord(a, b);
}

/** Inserts into an array already sorted by `compare`, keeping it sorted. */
export function insertSorted<T>(list: T[], item: T, compare: (a: T, b: T) => number) {
  let lo = 0, hi = list.length;
  while (lo < hi) {
    const mid = (lo + hi) >> 1;
    if (compare(list[mid], item) <= 0) lo = mid + 1; else hi = mid;
  }
  list.splice(lo, 0, item);
}
