import { Injectable } from '@angular/core';
import { environment } from '../environments/environment';

/** The dictionary searched when the caller doesn't pick one (see GET /api/dictionaries). */
export const DEFAULT_DICTIONARY = 'LOC5';

/**
 * The playing bag: a dictionary name (which also picks its letter bag) and per-letter stone counts.
 * Letters left out of `amend` keep their full count, so `{}` is the whole bag. `"?"` is the blank count.
 */
export interface Bag {
  name: string;
  amend: Record<string, number>;
}

export interface WordQuery {
  pattern: string;
  bag?: Bag;
  minValue?: number | null;
  maxValue?: number | null;
  limit?: number | null;
}

export interface WordDone {
  count: number;
  truncated: boolean;
}

/** The service could not be reached, or the stream broke before it finished. */
export class NetworkError extends Error {}

/**
 * Streams words from the API's Server-Sent Events endpoint.
 *
 * Uses fetch rather than EventSource: EventSource reconnects (and reruns the search)
 * on its own and cannot be cancelled as cleanly as an AbortSignal.
 */
@Injectable({ providedIn: 'root' })
export class WordApiService {
  async stream(q: WordQuery, onWord: (word: string) => void, signal?: AbortSignal): Promise<WordDone> {
    const body = {
      pattern: q.pattern,
      bag: q.bag ?? { name: DEFAULT_DICTIONARY, amend: {} },
      minValue: q.minValue ?? undefined,
      maxValue: q.maxValue ?? undefined,
      limit: q.limit ?? undefined,
    };
    return this.streamUrl(environment.apiUrl, onWord, signal, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
    });
  }

  /** Streams any endpoint that speaks the word/done/error SSE format (GET unless `init` says otherwise). */
  async streamUrl(url: string, onWord: (word: string) => void, signal?: AbortSignal, init: RequestInit = {}): Promise<WordDone> {
    let res: Response;
    try {
      res = await fetch(url, {
        ...init,
        signal,
        headers: { ...(init.headers as Record<string, string> | undefined), Accept: 'text/event-stream' },
      });
    } catch (e) {
      if ((e as Error).name === 'AbortError') throw e;
      throw new NetworkError('network');
    }
    if (!res.ok || !res.body) {
      const body = await res.json().catch(() => null);
      throw new Error(body?.error ?? `HTTP ${res.status}`);
    }

    const reader = res.body.pipeThrough(new TextDecoderStream()).getReader();
    let buffer = '';
    let event = 'message';
    let data: string[] = [];

    try {
      for (;;) {
        const { value, done } = await reader.read();
        if (done) break;
        buffer += value;

        let nl: number;
        while ((nl = buffer.indexOf('\n')) >= 0) {
          const line = buffer.slice(0, nl).replace(/\r$/, '');
          buffer = buffer.slice(nl + 1);

          if (line === '') {
            // Blank line: dispatch the event collected so far.
            const payload = data.join('\n');
            if (event === 'word') {
              onWord(payload);
            } else if (event === 'done') {
              return JSON.parse(payload) as WordDone;
            } else if (event === 'error') {
              throw new Error(JSON.parse(payload).error ?? 'Error');
            }
            event = 'message';
            data = [];
          } else if (line.startsWith('event:')) {
            event = line.slice(6).trim();
          } else if (line.startsWith('data:')) {
            data.push(line.slice(5).replace(/^ /, ''));
          }
          // Comments (":") and other fields are ignored.
        }
      }
    } catch (e) {
      if ((e as Error).name === 'AbortError' || !(e instanceof TypeError)) throw e;
      throw new NetworkError('network');
    } finally {
      reader.cancel().catch(() => {});
    }
    // The stream closed without a done or error event.
    throw new NetworkError('network');
  }
}
