import { Injectable, computed, inject, signal } from '@angular/core';
import { LetterCounts, NetworkError, WordApiService } from './word-api.service';

const DICT_KEY = 'wordfinder.dictionary';
export const VALUE_LIMIT = 99;

function clamp(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, Math.round(value) || 0));
}

/** One letter in the bag editor. */
export interface BagLetter {
  letter: string;
  /** Stones of this letter in the full bag. */
  max: number;
  /** Unticked letters are out of the bag (amend value 0). */
  enabled: boolean;
  /** Chosen count, 1..max; kept while unticked so ticking restores it. */
  count: number;
}

/** The dictionaries the API offers, the chosen one, and the edits to its letter bag. */
@Injectable({ providedIn: 'root' })
export class BagService {
  private api = inject(WordApiService);

  /** Dictionary name → full bag, in the order the API lists them. */
  private all = signal<Record<string, LetterCounts>>({});
  names = computed(() => Object.keys(this.all()));
  dictionary = signal<string | null>(null);
  /** 'network' or an error message when the list could not be loaded. */
  loadError = signal<string | null>(null);

  letters = signal<BagLetter[]>([]);
  fullTotal = computed(() => this.letters().reduce((n, l) => n + l.max, 0));
  total = computed(() => this.letters().reduce((n, l) => n + (l.enabled ? l.count : 0), 0));
  /** What the API needs: only letters that differ from the full bag. */
  amend = computed<LetterCounts>(() => {
    const amend: LetterCounts = {};
    for (const l of this.letters()) {
      if (!l.enabled) amend[l.letter] = 0;
      else if (l.count < l.max) amend[l.letter] = l.count;
    }
    return amend;
  });

  /** Minimum word value; 0 means no minimum. */
  minValue = signal(0);
  /** Maximum word value, only used while maxEnabled. */
  maxEnabled = signal(false);
  maxValue = signal(0);

  setMin(value: number) {
    const v = clamp(value, 0, VALUE_LIMIT);
    this.minValue.set(v);
    if (this.maxValue() < v) this.maxValue.set(v);
  }

  setMaxEnabled(enabled: boolean) {
    this.maxEnabled.set(enabled);
    // A freshly ticked maximum starts at the chosen minimum.
    if (enabled) this.maxValue.set(this.minValue());
  }

  /** Choosing a maximum also switches the limit on. */
  setMax(value: number) {
    this.maxEnabled.set(true);
    this.maxValue.set(clamp(value, this.minValue(), VALUE_LIMIT));
  }

  constructor() {
    this.load();
  }

  async load() {
    this.loadError.set(null);
    try {
      const all = await this.api.dictionaries();
      this.all.set(all);
      const names = Object.keys(all);
      let saved: string | null = null;
      try { saved = localStorage.getItem(DICT_KEY); } catch { /* storage unavailable */ }
      this.select(saved && names.includes(saved) ? saved : names[0] ?? null);
    } catch (e) {
      this.loadError.set(e instanceof NetworkError ? 'network' : (e as Error).message);
    }
  }

  /** Switching dictionary also switches to its full bag. */
  select(name: string | null) {
    this.dictionary.set(name);
    if (name) {
      try { localStorage.setItem(DICT_KEY, name); } catch { /* storage unavailable */ }
    }
    this.reset();
  }

  reset() {
    const bag = this.dictionary() ? this.all()[this.dictionary()!] ?? {} : {};
    this.letters.set(Object.entries(bag)
      .filter(([, max]) => max > 0)
      .map(([letter, max]) => ({ letter, max, enabled: true, count: max })));
  }

  setEnabled(letter: string, enabled: boolean) {
    this.update(letter, (l) => ({ ...l, enabled }));
  }

  /** A count of 0 or less (e.g. the down arrow at 1) unticks the letter and keeps its count, so ticking restores it. */
  setCount(letter: string, count: number) {
    if (!Number.isNaN(count) && count < 1) {
      this.update(letter, (l) => ({ ...l, enabled: false }));
      return;
    }
    this.update(letter, (l) => ({ ...l, count: clamp(count, 1, l.max) }));
  }

  /**
   * One more stone of a letter (typed in the bag popup): an unticked letter comes back with a single stone.
   * Returns whether the bag changed (not when the letter is already at its maximum).
   */
  addOne(letter: string): boolean {
    const l = this.letters().find((x) => x.letter === letter);
    if (!l || (l.enabled && l.count >= l.max)) return false;
    this.update(letter, (l) => (l.enabled ? { ...l, count: l.count + 1 } : { ...l, enabled: true, count: 1 }));
    return true;
  }

  /**
   * One stone fewer (SHIFT + letter in the bag popup); taking the last one unticks the letter.
   * Returns whether the bag changed (not when the letter is already unticked).
   */
  removeOne(letter: string): boolean {
    const l = this.letters().find((x) => x.letter === letter);
    if (!l?.enabled) return false;
    this.update(letter, (l) => (l.count > 1 ? { ...l, count: l.count - 1 } : { ...l, enabled: false }));
    return true;
  }

  /** The bag's own spelling of a typed letter, if it is in the bag. Only letters: the blank ('?') is not typed. */
  find(key: string): string | null {
    const k = key.normalize('NFC').toUpperCase();
    if (!/^\p{L}$/u.test(k)) return null;
    return this.letters().some((l) => l.letter === k) ? k : null;
  }

  private update(letter: string, f: (l: BagLetter) => BagLetter) {
    this.letters.update((ls) => ls.map((l) => (l.letter === letter ? f(l) : l)));
  }
}
