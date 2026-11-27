// Development: go through the ng serve proxy (proxy.conf.json) to avoid CORS.
export const environment = {
  apiUrl: '/api/words',
  anagramUrl: '/api/anagrams',
  /** Fake the anagram endpoint from /api/words (only until the real one exists). */
  mockAnagrams: true,
};
