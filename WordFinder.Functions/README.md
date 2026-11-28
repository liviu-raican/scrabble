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

Every stream starts with an SSE comment line, `: open`, sent right away so the connection opens before the first match. `EventSource` ignores it; a hand-written `fetch` parser should skip lines starting with `:`. Closing the connection (`EventSource.close()` or aborting the fetch) stops the search on the server within moments, even while it is finding nothing.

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

## Anagrams endpoint

`GET https://liviu-wordfinder.azurewebsites.net/api/anagrams`

Finds every dictionary word that uses **all** the given letters, plus up to 3 additional letters. Internally this is
`AllRule(MandatoryLettersRule(letters), LengthRule(N, maxAdded))`, where N is the number of letters.

| Query parameter | Required | Meaning |
| --- | --- | --- |
| `letters` | yes | One or more letters, e.g. `casă`, with no maximum: more letters than the dictionary's longest word just return no words. Uppercased and diacritic-folded like `pattern`; whitespace is ignored; anything other than A–Z is rejected. |
| `maxAdded` | no | How many letters may be added, 0 to 3. Default 3. `0` gives exact anagrams only. |
| `limit` | no | Maximum words returned, 1 to 10000. Default 2000. |

### Response

Same SSE stream as `/api/words`, except that each `word` event carries JSON:

```
event: word
data: {"word":"CASA","added":[],"addedAt":[]}

event: word
data: {"word":"ACASA","added":["A"],"addedAt":[4]}

event: word
data: {"word":"ABSCISA","added":["B","I","S"],"addedAt":[1,4,5]}

event: done
data: {"count":3,"truncated":false}
```

| Field | Meaning |
| --- | --- |
| `word` | the word, uppercase without diacritics |
| `added` | the letters added to the given ones, in word order; `added.length` is how many were added (0 means an exact anagram) |
| `addedAt` | zero-based positions of those letters in `word`, for highlighting. When a letter repeats, the given letters are matched left to right, so the later occurrences count as added (`CASA` + `A` → `ACASA`, position 4). |

`done` and `error` events are exactly as for `/api/words`. Words arrive in dictionary traversal order (roughly
alphabetical), not grouped by how many letters were added; sort on the client if needed.
