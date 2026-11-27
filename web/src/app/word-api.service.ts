import { Injectable } from '@angular/core';
import { environment } from '../environments/environment';

export interface WordQuery {
  pattern: string;
  letters?: string;
  minValue?: number | null;
  maxValue?: number | null;
  limit?: number | null;
}

export interface WordResult {
  pattern: string;
  letters: string | null;
  count: number;
  truncated: boolean;
  words: string[];
}

@Injectable({ providedIn: 'root' })
export class WordApiService {
  async search(q: WordQuery, signal?: AbortSignal): Promise<WordResult> {
    const params = new URLSearchParams({ pattern: q.pattern });
    if (q.letters) params.set('letters', q.letters);
    if (q.minValue != null) params.set('minValue', String(q.minValue));
    if (q.maxValue != null) params.set('maxValue', String(q.maxValue));
    if (q.limit != null) params.set('limit', String(q.limit));

    let res: Response;
    try {
      res = await fetch(`${environment.apiUrl}?${params}`, { signal });
    } catch (e) {
      if ((e as Error).name === 'AbortError') throw e;
      throw new Error('Could not reach the WordFinder service. Check your connection and try again.');
    }

    const body = await res.json().catch(() => null);
    if (!res.ok) {
      throw new Error(body?.error ?? `The service answered with HTTP ${res.status}.`);
    }
    return body as WordResult;
  }
}
