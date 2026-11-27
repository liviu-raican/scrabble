import { Component, computed, effect, inject, signal } from '@angular/core';
import { WordApiService, NetworkError } from './word-api.service';
import { Lang, LANGS, SYNTAX, TEXT } from './i18n';

const LANG_KEY = 'wordfinder.lang';
const RESULT_LIMIT = 1000;

@Component({
  selector: 'app-root',
  templateUrl: './app.component.html',
  styleUrl: './app.component.css',
})
export class AppComponent {
  private api = inject(WordApiService);

  readonly langs = LANGS;
  readonly syntax = SYNTAX;
  lang = signal<Lang>(this.loadLang());
  t = computed(() => TEXT[this.lang()]);

  pattern = signal('');
  /** The API ignores nothing, so all whitespace is stripped before sending. */
  cleanPattern = computed(() => this.pattern().replace(/\s+/g, ''));
  canSearch = computed(() => this.cleanPattern().length > 0);
  multiline = computed(() => this.pattern().includes('\n'));

  loading = signal(false);
  error = signal<string | null>(null);
  words = signal<string[]>([]);
  count = signal<number | null>(null);
  truncated = signal(false);
  resultsText = computed(() => this.words().join('\n'));

  private abort?: AbortController;

  constructor() {
    effect(() => {
      document.documentElement.lang = this.lang();
      document.title = this.t()['title'];
      try { localStorage.setItem(LANG_KEY, this.lang()); } catch { /* storage unavailable */ }
    });
  }

  countLabel(n: number): string {
    return n === 1 ? this.t()['count1'] : this.t()['countN'].replace('{n}', String(n));
  }

  onKeydown(e: KeyboardEvent) {
    // Ctrl+Enter sends; plain Enter adds a line (and switches to the multiline box).
    if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) {
      e.preventDefault();
      this.search();
    }
  }

  useExample(example: string) {
    this.pattern.set(example);
  }

  async search() {
    // Always start from an empty result list.
    this.words.set([]);
    this.count.set(null);
    this.truncated.set(false);
    this.error.set(null);
    if (!this.canSearch()) return;

    this.abort?.abort();
    this.abort = new AbortController();
    this.loading.set(true);
    try {
      const r = await this.api.search({ pattern: this.cleanPattern(), limit: RESULT_LIMIT }, this.abort.signal);
      this.words.set(r.words);
      this.count.set(r.count);
      this.truncated.set(r.truncated);
    } catch (e) {
      if ((e as Error).name === 'AbortError') return;
      this.error.set(e instanceof NetworkError ? this.t()['network'] : (e as Error).message);
    } finally {
      this.loading.set(false);
    }
  }

  private loadLang(): Lang {
    try {
      const saved = localStorage.getItem(LANG_KEY);
      if (saved === 'ro' || saved === 'fr' || saved === 'en') return saved;
    } catch { /* storage unavailable */ }
    return 'ro';
  }
}
