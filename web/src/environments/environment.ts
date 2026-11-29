// Production: call the Azure Function directly (CORS allows liviuraican.ro).
export const environment = {
  apiUrl: 'https://liviu-wordfinder.azurewebsites.net/api/words',
  anagramUrl: 'https://liviu-wordfinder.azurewebsites.net/api/anagrams',
  dictionariesUrl: 'https://liviu-wordfinder.azurewebsites.net/api/dictionaries',
};
