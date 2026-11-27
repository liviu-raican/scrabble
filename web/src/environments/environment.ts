// Production: call the Azure Function directly (CORS allows liviuraican.ro).
export const environment = {
  apiUrl: 'https://liviu-wordfinder.azurewebsites.net/api/words',
  anagramUrl: 'https://liviu-wordfinder.azurewebsites.net/api/anagrams',
  /** Fake the anagram endpoint from /api/words (only until the real one exists). */
  mockAnagrams: false,
};
