import { Component, HostListener, computed, effect, inject, signal } from '@angular/core';
import { WordApiService, NetworkError } from './word-api.service';
import { Lang, LANGS, SYNTAX, TEXT } from './i18n';
import { AnagramSearchService, normalizeLetters } from './anagram-search.service';
import { BagLetter, BagService } from './bag.service';
import { FoundWord, byScore, byWord, insertSorted, parseFoundWord } from './word-result';

type Tab = 'pattern' | 'anagram';
const BAG_COLUMN = 10;
const LANG_KEY = 'wordfinder.lang';
const RESULT_LIMIT = 1000;
/** Letters typed in the bag popup: how many are shown at most, and for how long each. */
const TYPED_MAX = 15;
const TYPED_LIFE_MS = 8000;

interface TypedLetter { id: number; letter: string; added: boolean; timer: ReturnType<typeof setTimeout>; }

@Component({
  selector: 'app-root',
  templateUrl: './app.component.html',
  styleUrl: './app.component.css',
})
export class AppComponent {
  private api = inject(WordApiService);

  readonly langs = LANGS;
  /** Ordinary patterns, then the special ones (those with a collapsible description), listed last under their own heading. */
  readonly syntaxSections = [SYNTAX.filter((s) => !s.examples), SYNTAX.filter((s) => s.examples)];
  lang = signal<Lang>(this.loadLang());
  t = computed(() => TEXT[this.lang()]);

  readonly anagrams = inject(AnagramSearchService);
  readonly bag = inject(BagService);
  bagOpen = signal(false);
  /** Bag letters split into columns of at most 10. */
  bagColumns = computed(() => {
    const ls = this.bag.letters();
    const cols: BagLetter[][] = [];
    for (let i = 0; i < ls.length; i += BAG_COLUMN) cols.push(ls.slice(i, i + BAG_COLUMN));
    return cols;
  });
  /** Keys typed in the bag popup that changed the bag, oldest first; shown instead of the subtitle while any remain. */
  typed = signal<TypedLetter[]>([]);
  private typedId = 0;
  tab = signal<Tab>(location.hash === '#anagrame' ? 'anagram' : 'pattern');

  pattern = signal('');
  /** The API ignores nothing, so all whitespace is stripped before sending. */
  cleanPattern = computed(() => this.pattern().replace(/\s+/g, ''));
  canSearch = computed(() => this.cleanPattern().length > 0 && this.bag.dictionary() !== null);
  multiline = computed(() => this.pattern().includes('\n'));

  loading = signal(false);
  error = signal<string | null>(null);
  /** Words shown so far, always sorted (alphabetically, or by score when sortByScore). */
  results = signal<FoundWord[]>([]);
  received = computed(() => this.results().length);
  sortByScore = signal(false);
  private sorted: FoundWord[] = [];
  /** Final count from the server's done event; null while streaming. */
  count = signal<number | null>(null);
  truncated = signal(false);

  private abort?: AbortController;
  private pending: string[] = [];
  private frame?: number;

  constructor() {
    effect(() => {
      document.documentElement.lang = this.lang();
      this.api.language = this.lang();
      document.title = this.t()['title'];
      try { localStorage.setItem(LANG_KEY, this.lang()); } catch { /* storage unavailable */ }
    });
  }

  selectDictionary(name: string) {
    this.bag.select(name);
    this.anagrams.restart();
  }

  /** Small line under the letter count: the value filter, if any. */
  valueCaption = computed(() => {
    const min = this.bag.minValue();
    if (this.bag.maxEnabled()) {
      return this.t()['valueRange'].replace('{min}', String(min)).replace('{max}', String(this.bag.maxValue()));
    }
    return min > 0 ? this.t()['valueMin'].replace('{min}', String(min)) : null;
  });

  /** Clearing the max box removes the limit; any number in it sets one. */
  onMaxInput(el: HTMLInputElement) {
    if (el.value === '') this.bag.setMaxEnabled(false);
    else if (!Number.isNaN(el.valueAsNumber)) this.bag.setMax(el.valueAsNumber);
  }

  lettersLabel(n: number): string {
    return n === 1 ? this.t()['letters1'] : this.t()['lettersN'].replace('{n}', String(n));
  }

  /** Message for the dictionary list failing to load, if it did. */
  dictionaryError(): string | null {
    const e = this.bag.loadError();
    return e === 'network' ? this.t()['network'] : e;
  }

  /**
   * In the bag popup, typing a letter adds one of its stones and SHIFT + letter removes one. Keys go to the number
   * boxes as usual while one of them has the focus. Only letters react; the blank is changed with its own box.
   */
  @HostListener('document:keydown', ['$event'])
  onBagKey(event: KeyboardEvent) {
    // AltGr (reported as Ctrl+Alt on Windows) types letters such as Ă, so it is allowed through.
    const shortcut = (event.ctrlKey || event.altKey) && !event.getModifierState('AltGraph');
    if (!this.bagOpen() || shortcut || event.metaKey || event.key.length !== 1) return;
    const target = event.target as HTMLElement | null;
    if (target instanceof HTMLInputElement && target.type !== 'checkbox') return;

    const letter = this.bag.find(event.key);
    if (!letter) return;
    event.preventDefault();
    const added = !event.shiftKey;
    if (added ? this.bag.addOne(letter) : this.bag.removeOne(letter)) this.pushTyped(letter, added);
  }

  /** Queue a typed letter for 8 s; past 15 letters the oldest goes first. */
  private pushTyped(letter: string, added: boolean) {
    const id = ++this.typedId;
    const timer = setTimeout(() => this.typed.update((q) => q.filter((t) => t.id !== id)), TYPED_LIFE_MS);
    this.typed.update((q) => {
      const next = [...q, { id, letter, added, timer }];
      next.splice(0, Math.max(0, next.length - TYPED_MAX)).forEach((t) => clearTimeout(t.timer));
      return next;
    });
  }

  @HostListener('document:keydown.escape')
  closeBag() {
    this.bagOpen.set(false);
    this.typed().forEach((t) => clearTimeout(t.timer));
    this.typed.set([]);
  }

  countLabel(n: number): string {
    return n === 1 ? this.t()['count1'] : this.t()['countN'].replace('{n}', String(n));
  }

  /** Help entries whose detailed explanation is expanded (all collapsed at start). */
  private open = signal<ReadonlySet<string>>(new Set());

  isOpen(key: string): boolean {
    return this.open().has(key);
  }

  toggle(key: string) {
    this.open.update((s) => {
      const next = new Set(s);
      if (!next.delete(key)) next.add(key);
      return next;
    });
  }

  /** Keep the pattern in capitals (typed or pasted), without moving the caret. */
  onInput(el: HTMLTextAreaElement) {
    const upper = el.value.toLocaleUpperCase('ro-RO');
    if (upper !== el.value) {
      const { selectionStart, selectionEnd, selectionDirection } = el;
      el.value = upper;
      // Romanian letters keep their length when capitalised; clamp just in case.
      el.setSelectionRange(Math.min(selectionStart, upper.length), Math.min(selectionEnd, upper.length), selectionDirection);
    }
    this.pattern.set(upper);
  }

  selectTab(tab: Tab) {
    this.tab.set(tab);
    history.replaceState(null, '', tab === 'anagram' ? '#anagrame' : location.pathname + location.search);
  }

  /** Anagram box: capitals and letters only, searched as you type. */
  onLettersInput(el: HTMLInputElement) {
    const caret = el.selectionStart ?? el.value.length;
    const clean = normalizeLetters(el.value);
    if (clean !== el.value) {
      const pos = normalizeLetters(el.value.slice(0, caret)).length;
      el.value = clean;
      el.setSelectionRange(pos, pos);
    }
    this.anagrams.setLetters(clean);
  }

  anagramError(): string | null {
    const e = this.anagrams.error();
    return e === 'network' ? this.t()['network'] : e;
  }

  onKeydown(e: KeyboardEvent) {
    // Ctrl+Enter sends; plain Enter adds a line (and switches to the multiline box).
    if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) {
      e.preventDefault();
      this.search();
    }
  }


  async search() {
    // A new search cancels any stream still running and always empties the results.
    this.abort?.abort();
    if (this.frame != null) { cancelAnimationFrame(this.frame); this.frame = undefined; }
    this.pending = [];
    this.sorted = [];
    this.results.set([]);
    this.count.set(null);
    this.truncated.set(false);
    this.error.set(null);
    if (!this.canSearch()) return;

    const ctrl = new AbortController();
    this.abort = ctrl;
    this.loading.set(true);
    try {
      const done = await this.api.stream(
        {
          pattern: this.cleanPattern(),
          dictionary: this.bag.dictionary()!,
          amend: this.bag.amend(),
          // 0 means no minimum; sending it would still switch on the API's value rule.
          minValue: this.bag.minValue() > 0 ? this.bag.minValue() : null,
          maxValue: this.bag.maxEnabled() ? this.bag.maxValue() : null,
          limit: RESULT_LIMIT,
        },
        (w) => this.queue(w),
        ctrl.signal,
      );
      this.flush();
      this.count.set(done.count);
      this.truncated.set(done.truncated);
    } catch (e) {
      if (ctrl.signal.aborted) return;
      this.flush();
      this.error.set(e instanceof NetworkError ? this.t()['network'] : (e as Error).message);
    } finally {
      if (this.abort === ctrl) this.loading.set(false);
    }
  }

  /** Words arrive one by one; paint them at most once per frame. */
  private queue(word: string) {
    this.pending.push(word);
    if (this.frame == null) {
      this.frame = requestAnimationFrame(() => this.flush());
    }
  }

  /** Insert the words that arrived since the last frame into their sorted places. */
  private flush() {
    if (this.frame != null) { cancelAnimationFrame(this.frame); this.frame = undefined; }
    if (!this.pending.length) return;
    const compare = this.sortByScore() ? byScore : byWord;
    for (const data of this.pending) insertSorted(this.sorted, parseFoundWord(data), compare);
    this.pending = [];
    this.results.set([...this.sorted]);
  }

  toggleScoreSort() {
    this.sortByScore.update((v) => !v);
    this.sorted.sort(this.sortByScore() ? byScore : byWord);
    this.results.set([...this.sorted]);
  }

  private loadLang(): Lang {
    try {
      const saved = localStorage.getItem(LANG_KEY);
      if (saved === 'ro' || saved === 'fr' || saved === 'en') return saved;
    } catch { /* storage unavailable */ }
    return 'ro';
  }
}
