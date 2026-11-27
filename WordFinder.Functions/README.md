# WordFinder API

HTTP-triggered Azure Function (isolated worker, .NET 10) that exposes `WordSearch.WordFinder`
over the embedded Romanian dictionary.

## Endpoint

`GET https://liviu-wordfinder.azurewebsites.net/api/words`

| Query parameter | Required | Meaning |
| --- | --- | --- |
| `pattern` | yes | WordFinder pattern, up to 300 characters. Case-insensitive; Romanian diacritics are folded (ă, â → A, î → I, ș → S, ț → T), since the dictionary has none. |
| `letters` | no | The stones available, e.g. `CASA?`, normalized like `pattern`. `?` or `_` is a blank. Omit to use the full Romanian bag. |
| `minValue` | no | Minimum word value. Setting `minValue` or `maxValue` switches on the value rule, which only allows words buildable from `letters`. Without them, `letters` only affects the point-value tokens (`1`..`0`), so `pattern=*&letters=CASA` returns any word. |
| `maxValue` | no | Maximum word value. Must be at least `minValue`. |
| `limit` | no | Maximum words returned, 1 to 10000. Default 2000. |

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
| `x&y` | both must match |
| `x|y` | either matches |

Precedence works like regular expressions: a sequence binds tightest, then `&`, then `|`. So `CA?|PA?` means `(CA?)|(PA?)`, `{5}&C*` needs no parentheses, and `{5}&C*|*A` means `({5}&C*)|(*A)`. Use parentheses to scope an alternative inside a word, as in `CA(S|R)A`.

### Response: Server-Sent Events

The response is `text/event-stream`. Words are sent the moment WordFinder finds them:

```
event: word
data: CABAZ

event: word
data: CABLA

event: done
data: {"count":2,"truncated":false}
```

| Event | `data` | Meaning |
| --- | --- | --- |
| `word` | the word, plain text | one match |
| `done` | `{"count": n, "truncated": bool}` | end of stream; `truncated` is true when `limit` or the 30 second time budget stopped the search |
| `error` | `{"error": "message"}` | invalid parameters or pattern; ends the stream (HTTP status is still 200) |

Exactly one `done` or `error` event ends every stream. **Close the `EventSource` on either one**, otherwise the
browser reconnects and runs the search again.

### Example

```js
const url = new URL("https://liviu-wordfinder.azurewebsites.net/api/words");
url.searchParams.set("pattern", "{5}&C*");
const source = new EventSource(url);
source.addEventListener("word", e => console.log(e.data));
source.addEventListener("done", e => { source.close(); console.log(JSON.parse(e.data)); });
source.addEventListener("error", e => { source.close(); if (e.data) console.error(JSON.parse(e.data).error); });
```

`EventSource` fires its own `error` event (without `data`) on network failures, hence the `e.data` check.

CORS allows `liviuraican.ro` and `www.liviuraican.ro` (http and https).
