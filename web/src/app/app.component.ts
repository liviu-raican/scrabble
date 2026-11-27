import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { WordApiService, WordResult } from './word-api.service';

interface SyntaxRow { token: string; meaning: string; example?: string; }

@Component({
  selector: 'app-root',
  imports: [FormsModule],
  templateUrl: './app.component.html',
  styleUrl: './app.component.css',
})
export class AppComponent {
  private api = inject(WordApiService);

  pattern = signal('');
  letters = signal('');
  minValue = signal<number | null>(null);
  maxValue = signal<number | null>(null);
  limit = signal<number>(200);

  loading = signal(false);
  error = signal<string | null>(null);
  result = signal<WordResult | null>(null);
  showHelp = signal(false);

  private abort?: AbortController;

  /** Value filters only apply when letters are given, per the API's value rule. */
  valueRuleActive = computed(() => this.minValue() != null || this.maxValue() != null);

  readonly syntax: SyntaxRow[] = [
    { token: 'ABC', meaning: 'that exact sequence of letters', example: 'CAS*' },
    { token: '?', meaning: 'any one letter', example: 'C?S?' },
    { token: '*', meaning: 'any run of letters, even none', example: '*ARE' },
    { token: '/  \\', meaning: 'a vowel / a consonant', example: '\\/\\/' },
    { token: '1 … 9, 0', meaning: 'a letter worth exactly that many points (0 = 10)', example: '*0*' },
    { token: '5+  5-', meaning: 'a letter worth at least / at most that many points', example: '*8+*' },
    { token: '{5}  {4-6}  {7-}  {-3}', meaning: 'word length: exact, range, at least, at most', example: '{7-}&(*Z*)' },
    { token: '#', meaning: 'a whole dictionary word', example: '#ARE' },
    { token: '[x]', meaning: 'x is optional', example: 'CAS[A]' },
    { token: '(x)', meaning: 'grouping', example: '(MA|PA)*' },
    { token: 'x&y', meaning: 'both must match (only joins the single items next to it)', example: '{5}&(C*)' },
    { token: 'x|y', meaning: 'either one matches', example: 'C*|*C' },
  ];

  constructor() {
    // Restore a search from the address bar so results can be shared.
    const p = new URLSearchParams(location.search);
    if (p.get('pattern')) {
      this.pattern.set(p.get('pattern')!);
      this.letters.set(p.get('letters') ?? '');
      this.minValue.set(this.num(p.get('minValue')));
      this.maxValue.set(this.num(p.get('maxValue')));
      this.limit.set(this.num(p.get('limit')) ?? 200);
      this.search();
    }
  }

  useExample(example: string) {
    this.pattern.set(example);
    this.search();
  }

  clear() {
    this.abort?.abort();
    this.pattern.set('');
    this.letters.set('');
    this.minValue.set(null);
    this.maxValue.set(null);
    this.limit.set(200);
    this.result.set(null);
    this.error.set(null);
    this.loading.set(false);
    history.replaceState(null, '', location.pathname);
  }

  async search() {
    const pattern = this.pattern().trim();
    if (!pattern) {
      this.error.set('Type a pattern first. Use * to match any word.');
      return;
    }
    const min = this.minValue(), max = this.maxValue();
    if (min != null && max != null && max < min) {
      this.error.set('Maximum value must be at least the minimum value.');
      return;
    }

    this.abort?.abort();
    this.abort = new AbortController();
    this.loading.set(true);
    this.error.set(null);

    const query = {
      pattern,
      letters: this.letters().trim().toUpperCase() || undefined,
      minValue: min,
      maxValue: max,
      limit: this.limit() || 200,
    };
    this.syncUrl(query);

    try {
      this.result.set(await this.api.search(query, this.abort.signal));
    } catch (e) {
      if ((e as Error).name === 'AbortError') return;
      this.result.set(null);
      this.error.set((e as Error).message);
    } finally {
      this.loading.set(false);
    }
  }

  private syncUrl(q: Record<string, string | number | null | undefined>) {
    const p = new URLSearchParams();
    for (const [k, v] of Object.entries(q)) {
      if (v != null && v !== '' && !(k === 'limit' && v === 200)) p.set(k, String(v));
    }
    history.replaceState(null, '', `${location.pathname}?${p}`);
  }

  private num(v: string | null): number | null {
    if (v == null || v === '') return null;
    const n = Number(v);
    return Number.isFinite(n) ? n : null;
  }
}
