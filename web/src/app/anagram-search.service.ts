import { Injectable, inject, signal } from '@angular/core';
import { environment } from '../environments/environment';
import { NetworkError, WordApiService, WordDone } from './word-api.service';

/** A run of letters in a result, either from the rack or added. */
export interface Segment { text: string; extra: boolean; }

export interface Anagram {
  word: string;
  /** How many letters were added to the typed ones. */
  extra: number;
  segments: Segment[];
}

const DEBOUNCE_MS = 250;

/** Keeps capital letters only, the way the anagram box shows them. */
export function normalizeLetters(value: string): string {
  return value.toLocaleUpperCase('ro-RO').replace(/[^\p{L}]/gu, '');
}

/**
 * Splits a word into rack letters and added letters. Rack letters are matched left
 * to right, so for rack CAS the word CASA shows the last A as added.
 */
export function markExtra(word: string, rack: string): Anagram {
  const left = new Map<string, number>();
  for (const c of rack) left.set(c, (left.get(c) ?? 0) + 1);

  const segments: Segment[] = [];
  let extra = 0;
  for (const c of word) {
    const n = left.get(c) ?? 0;
    const isExtra = n === 0;
    if (isExtra) extra++; else left.set(c, n - 1);
    const last = segments[segments.length - 1];
    if (last && last.extra === isExtra) last.text += c;
    else segments.push({ text: c, extra: isExtra });
  }
  return { word, extra, segments };
}

const collator = new Intl.Collator('ro');
function compare(a: Anagram, b: Anagram): number {
  return a.extra - b.extra || collator.compare(a.word, b.word);
}

@Injectable({ providedIn: 'root' })
export class AnagramSearchService {
  private api = inject(WordApiService);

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
    clearTimeout(this.timer);
    this.abort?.abort();
    this.reset();
    if (value) this.timer = setTimeout(() => this.run(value), DEBOUNCE_MS);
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
      const done = environment.mockAnagrams
        ? await this.mock(rack, ctrl.signal)
        : await this.api.streamUrl(`${environment.anagramUrl}?${new URLSearchParams({ letters: rack })}`,
            (w) => this.queue(w), ctrl.signal);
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
    const rack = this.letters();
    for (const w of this.pending) {
      const a = markExtra(w, rack);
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

  /**
   * Stand-in for the anagram endpoint while it is being built: asks /api/words for
   * words of the right length and keeps those that use every typed letter.
   */
  private async mock(rack: string, signal: AbortSignal): Promise<WordDone> {
    const n = rack.length;
    let count = 0;
    const done = await this.api.stream({ pattern: `{${n}-${n + 3}}`, limit: 10000 }, (w) => {
      if (markExtra(w, rack).extra === w.length - n) { count++; this.queue(w); }
    }, signal);
    return { count, truncated: done.truncated };
  }
}
