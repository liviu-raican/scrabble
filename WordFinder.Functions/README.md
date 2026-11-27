# WordFinder API

HTTP-triggered Azure Function (isolated worker, .NET 10) that exposes `WordSearch.WordFinder`
over the embedded Romanian dictionary.

## Endpoint

`GET https://liviu-wordfinder.azurewebsites.net/api/words`

| Query parameter | Required | Meaning |
| --- | --- | --- |
| `pattern` | yes | WordFinder pattern, up to 300 characters. Case-insensitive. |
| `letters` | no | The stones available, e.g. `CASA?`. `?` or `_` is a blank. Omit to use the full Romanian bag. |
| `minValue` | no | Minimum word value. Setting `minValue` or `maxValue` switches on the value rule, which only allows words buildable from `letters`. Without them, `letters` only affects the point-value tokens (`1`..`0`), so `pattern=*&letters=CASA` returns any word. |
| `maxValue` | no | Maximum word value. Must be at least `minValue`. |
| `limit` | no | Maximum words returned, 1 to 2000. Default 200. |

Remember to URL-encode the pattern (`encodeURIComponent`), since it uses `&`, `#`, `?`, `+` and `/`.

### Pattern syntax

| Token | Matches |
| --- | --- |
| `ABC` | that literal sequence |
| `?` | any one letter |
| `*` | any run of letters (including none) |
| `/` | a vowel; `\` a consonant |
| `1`..`9`, `0` (=10) | a letter worth exactly that many points; add `+` for at least, `-` for at most |
| `{n}`, `{n-m}`, `{n-}`, `{-m}` | word length constraints |
| `#` | a dictionary word |
| `[x]` | optional `x` |
| `(x)` | grouping |
| `x&y` | both must match (binds tighter than `|`) |
| `x|y` | either matches |

Note that `&` joins only the single items on either side of it, so write `{5}&(C*)` rather than `{5}&C*`.

### Response

```json
{ "pattern": "cas*", "letters": null, "count": 10, "truncated": true, "words": ["CASABILA", "..."] }
```

`truncated` is true when the limit (or a 10 second time budget) stopped the search early.
Errors come back as HTTP 400 with `{ "error": "..." }`.

### Example

```js
const url = new URL("https://liviu-wordfinder.azurewebsites.net/api/words");
url.searchParams.set("pattern", "{5}&(C*)");
const { words } = await (await fetch(url)).json();
```

CORS allows `liviuraican.ro` and `www.liviuraican.ro` (http and https).
