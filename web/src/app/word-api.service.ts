import { Injectable } from '@angular/core';
import { environment } from '../environments/environment';

export interface WordQuery {
  pattern: string;
  letters?: string;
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
    const params = new URLSearchParams({ pattern: q.pattern });
    if (q.letters) params.set('letters', q.letters);
    if (q.minValue != null) params.set('minValue', String(q.minValue));
    if (q.maxValue != null) params.set('maxValue', String(q.maxValue));
    if (q.limit != null) params.set('limit', String(q.limit));
    return this.streamUrl(`${environment.apiUrl}?${params}`, onWord, signal);
  }

  /** Streams any endpoint that speaks the word/done/error SSE format. */
  async streamUrl(url: string, onWord: (word: string) => void, signal?: AbortSignal): Promise<WordDone> {
    let res: Response;
    try {
      res = await fetch(url, {
        signal,
        headers: { Accept: 'text/event-stream' },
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
