# WordFinder web page

Static Angular page that calls the WordFinder Azure Function
(`https://liviu-wordfinder.azurewebsites.net/api/words`, see `WordFinder.Functions/README.md`).
It is deployed to https://liviuraican.ro/scrabble/.

## Develop

```powershell
npm install
npm start
```

Open http://localhost:4200. `ng serve` proxies `/api` to Azure (`proxy.conf.json`),
so CORS on the Function App does not need to allow localhost.

## Build and deploy

```powershell
npm run build
```

Upload the **contents** of `dist/wordfinder/browser/` (including the hidden `.htaccess`)
into the `scrabble` folder on the server.

To host it in another folder, build with a different base href, for example
`npx ng build --base-href /other/`. The page calls the API directly in production, so that
origin must be in the Function App's CORS list.
