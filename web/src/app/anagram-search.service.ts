import { Injectable, inject, signal } from '@angular/core';
import { environment } from '../environments/environment';
import { NetworkError, WordApiService } from './word-api.service';
import { BagService } from './bag.service';

/** A run of letters in a result, either from the rack or added. */
export interface Segment { text: string; extra: boolean; }

export interface Anagram {
  word: string;
  /** How many letters were added to the typed ones. */
  extra: number;
  segments: Segment[];
}

const DEBOUNCE_MS = 250;
/** Ask for everything the API allows, so the words with fewest added letters are never cut off. */
const LIMIT = 10000;

/** Keeps capital letters only, the way the anagram box shows them. */
export function normalizeLetters(value: string): string {
  return value.toLocaleUpperCase('ro-RO').replace(/[^\p{L}]/gu, '');
}

/** One `word` event from /api/anagrams. */
interface AnagramEvent {
  word: string;
  /** Positions of the added letters (newer API), or the added letters themselves (older API). */
  added: number[] | string[];
  /** Positions of the added letters, only sent by the older API. */
  addedAt?: number[];
}

/** Splits a word into typed letters and added letters, using the positions the API sends. */
export function toAnagram(e: AnagramEvent): Anagram {
  const positions = e.addedAt ?? (e.added as number[]);
  const at = new Set(positions);
  const segments: Segment[] = [];
  [...e.word].forEach((c, i) => {
    const isExtra = at.has(i);
    const last = segments[segments.length - 1];
    if (last && last.extra === isExtra) last.text += c;
    else segments.push({ text: c, extra: isExtra });
  });
  return { word: e.word, extra: positions.length, segments };
}

const collator = new Intl.Collator('ro');
function compare(a: Anagram, b: Anagram): number {
  return a.extra - b.extra || collator.compare(a.word, b.word);
}

@Injectable({ providedIn: 'root' })
export class AnagramSearchService {
  private api = inject(WordApiService);
  private bag = inject(BagService);

  letters = signal('');
  loading = signal(false);
  /** Error text from the API, or 'network' when it could not be reached. */
  error = signal<string | null>(null);
  /** Always sorted by added letters, then alphabetically. */
  results = signal<Anagram[]>([]);
  count = signal<number | null>(null);
  truncated = signal(false);

  private sorted: Anagram[] = [];
  private pending: string[] = [];
  private frame?: number;
  private timer?: ReturnType<typeof setTimeout>;
  private abort?: AbortController;

  /** Call on every keystroke; the search starts once typing pauses. */
  setLetters(value: string) {
    if (value === this.letters()) return;
    this.letters.set(value);
    this.restart();
  }

  /** Searches the current letters again, e.g. after the dictionary changed. */
  restart() {
    const value = this.letters();
    clearTimeout(this.timer);
    this.abort?.abort();
    this.reset();
    if (value && this.bag.dictionary()) this.timer = setTimeout(() => this.run(value), DEBOUNCE_MS);
  }

  private reset() {
    if (this.frame != null) { cancelAnimationFrame(this.frame); this.frame = undefined; }
    this.sorted = [];
    this.pending = [];
    this.results.set([]);
    this.count.set(null);
    this.truncated.set(false);
    this.error.set(null);
    this.loading.set(false);
  }

  private async run(rack: string) {
    const ctrl = new AbortController();
    this.abort = ctrl;
    this.loading.set(true);
    try {
      const params = new URLSearchParams({ dictionary: this.bag.dictionary()!, letters: rack, limit: String(LIMIT) });
      const done = await this.api.streamUrl(`${environment.anagramUrl}?${params}`, (w) => this.queue(w), ctrl.signal);
      if (ctrl.signal.aborted) return;
      this.flush();
      this.count.set(done.count);
      this.truncated.set(done.truncated);
    } catch (e) {
      if (ctrl.signal.aborted) return;
      this.flush();
      this.error.set(e instanceof NetworkError ? 'network' : (e as Error).message);
    } finally {
      if (this.abort === ctrl) this.loading.set(false);
    }
  }

  private queue(word: string) {
    this.pending.push(word);
    if (this.frame == null) this.frame = requestAnimationFrame(() => this.flush());
  }

  /** Insert the words that arrived since the last frame into their sorted places. */
  private flush() {
    if (this.frame != null) { cancelAnimationFrame(this.frame); this.frame = undefined; }
    if (!this.pending.length) return;
    for (const data of this.pending) {
      const a = toAnagram(JSON.parse(data) as AnagramEvent);
      let lo = 0, hi = this.sorted.length;
      while (lo < hi) {
        const mid = (lo + hi) >> 1;
        if (compare(this.sorted[mid], a) <= 0) lo = mid + 1; else hi = mid;
      }
      this.sorted.splice(lo, 0, a);
    }
    this.pending = [];
    this.results.set([...this.sorted]);
  }

}
