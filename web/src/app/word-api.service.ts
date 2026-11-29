import { Injectable } from '@angular/core';
import { environment } from '../environments/environment';

/** Letter → stones in the bag ("?" is the blanks). */
export type LetterCounts = Record<string, number>;

export interface WordQuery {
  pattern: string;
  /** Dictionary name; it also picks the letter bag. */
  dictionary: string;
  /** Only the letters whose count differs from the full bag; {} is the whole bag. */
  amend: LetterCounts;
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
 * Talks to the WordFinder API. Results are Server-Sent Events read with fetch rather
 * than EventSource: /api/words is a POST, and EventSource reconnects (rerunning the
 * search) on its own and cannot be cancelled as cleanly as an AbortSignal.
 */
@Injectable({ providedIn: 'root' })
export class WordApiService {
  /** Page language, sent as Accept-Language so API errors come back in it. */
  language = 'ro';

  /** Dictionary name → full letter bag. */
  async dictionaries(): Promise<Record<string, LetterCounts>> {
    let res: Response;
    try {
      res = await fetch(environment.dictionariesUrl);
    } catch {
      throw new NetworkError('network');
    }
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    return res.json();
  }

  stream(q: WordQuery, onWord: (word: string) => void, signal?: AbortSignal): Promise<WordDone> {
    const body: Record<string, unknown> = { pattern: q.pattern, bag: { name: q.dictionary, amend: q.amend } };
    if (q.minValue != null) body['minValue'] = q.minValue;
    if (q.maxValue != null) body['maxValue'] = q.maxValue;
    if (q.limit != null) body['limit'] = q.limit;
    return this.streamUrl(environment.apiUrl, onWord, signal, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
    });
  }

  /** Streams any endpoint that speaks the word/done/error SSE format. */
  async streamUrl(url: string, onWord: (word: string) => void, signal?: AbortSignal, init: RequestInit = {}): Promise<WordDone> {
    let res: Response;
    try {
      res = await fetch(url, {
        ...init,
        signal,
        headers: {
          Accept: 'text/event-stream',
          'Accept-Language': this.language,
          ...(init.headers as Record<string, string> | undefined),
        },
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
          // Comments (": open") and other fields are ignored.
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
