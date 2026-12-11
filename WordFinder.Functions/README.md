# WordFinder API

HTTP-triggered Azure Functions (isolated worker, .NET 10) that expose `WordSearch.WordFinder` over the embedded
dictionaries, each played with its official letter bag: `LOC5` (Romanian) and `FR` (French, ODS9 word list), listed in that
order by `GET /api/dictionaries`.

## Endpoint

`POST https://liviu-wordfinder.azurewebsites.net/api/words` with a JSON body (`Content-Type: application/json`):

```json
{ "pattern": "{5}&C*", "bag": { "name": "LOC5", "amend": { "A": 3, "?": 0 } }, "limit": 1000 }
```

| Field | Required | Meaning |
| --- | --- | --- |
| `pattern` | yes | WordFinder pattern, up to 300 characters. Case-insensitive. Diacritics are kept as typed, so they must match the dictionary's spelling. |
| `bag.name` | yes | Dictionary to search, from `GET /api/dictionaries` (case-insensitive). It also picks the letter bag. |
| `bag.amend` | yes | Letter → stone count in the playing bag, e.g. `{ "A": 3, "C": 0 }`. Letters left out keep their full count, so `{}` is the whole bag. `"?"` (or `"_"`) sets the blanks. Keys are normalized like `pattern`; a count must be between 0 and the letter's full count. |
| `minValue` | no | Minimum word value. Results are always limited to words buildable from the playing bag (blanks can stand for any letter). |
| `maxValue` | no | Maximum word value. Must be at least `minValue`. |
| `limit` | no | Maximum words returned, 1 to 10000. Default 2000. |


### Language of error messages

Send the standard `Accept-Language` header (`en`, `ro` or `fr`; regional variants such as `fr-FR` and quality lists such as
`ro-RO,ro;q=0.9,en;q=0.8` work). `error` messages come back in the best supported match, English when the header is
missing or names no supported language. The response says which one was used in `Content-Language`. The messages come
from `Resources/Messages*.resx` in each project (English neutral, Romanian and French satellites).

### Pattern syntax

| Token | Matches |
| --- | --- |
| `ABC` | that literal sequence |
| `?` | any one letter |
| `*` | any run of letters (including none) |
| `/` | a vowel (A E I O U Y and their accented forms); `\` a consonant (any other letter of the bag) |
| `1`..`9`, `0` (=10) | a letter worth exactly that many points; add `+` for at least, `-` for at most |
| `{n}`, `{n-m}`, `{n-}`, `{-m}` | word length constraints |
| `#` | a dictionary word |
| `[x]` | optional `x` |
| `(x)` | grouping |
| `x&y` | both must match |
| `x|y` | either matches |
| `!(x)` | any group of letters that `x` does not match, e.g. `!(A*)` is any group not starting with A. The round brackets are required. |
| `{ABC}` | a group containing all these letters, in any order, possibly with others (only letters allowed) |
| `{CA#A}` | one letter that makes a dictionary word when put in place of `#` (only letters and exactly one `#`) |
| `x@{A3B?}` | `x` may only use the stones of this mini-bag: letters and `?`, each optionally followed by a count, so `{A3BAA2}` is six A and one B. Each `?` allows one more stone from the rest of the full letter bag, so `{CA?2}` is C, A and any two other stones. The letters must exist in the full letter bag. |

Precedence works like regular expressions: a sequence binds tightest, then `&`, then `|`. So `CA?|PA?` means `(CA?)|(PA?)`, `{5}&C*` needs no parentheses, and `{5}&C*|*A` means `({5}&C*)|(*A)`. Use parentheses to scope an alternative inside a word, as in `CA(S|R)A`. A mini-bag `@{...}` binds loosest: it applies to everything on its left up to the enclosing bracket, so `CA|PA@{P?}` bags `(CA|PA)` while `{3}(#@{ABCD})` bags only `#`. `{` followed by a digit, `-` or `}` is a length rule; anything else is a letter group.

### Response: Server-Sent Events

The response is `text/event-stream`. Words are sent the moment WordFinder finds them:

```
event: word
data: {"word":"CABAZ","score":22}

event: word
data: {"word":"CA(B)LA","score":4}

event: done
data: {"count":2,"truncated":false}
```

| Event | `data` | Meaning |
| --- | --- | --- |
| `word` | `{"word": "CA(B)LA", "score": 4}` | one match. Letters played with a blank are in parentheses; `score` is the sum of the letter values from the bag, blanks counting 0 |
| `done` | `{"count": n, "truncated": bool}` | end of stream; `truncated` is true when `limit` or the 30 second time budget stopped the search |
| `error` | `{"error": "message"}` | invalid parameters or pattern; ends the stream (HTTP status is still 200) |

Every stream starts with an SSE comment line, `: open`, sent right away so the connection opens before the first match; skip lines starting with `:`. Exactly one `done` or `error` event ends every stream. Aborting the request stops the search on the server within moments, even while it is finding nothing.

Because `/api/words` is a POST, `EventSource` (GET only) can't call it: read the stream with `fetch`.

### Example

```js
const controller = new AbortController(); // controller.abort() cancels the search
const res = await fetch("https://liviu-wordfinder.azurewebsites.net/api/words", {
  method: "POST",
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify({ pattern: "{5}&C*", bag: { name: "LOC5", amend: {} } }),
  signal: controller.signal,
});
const reader = res.body.pipeThrough(new TextDecoderStream()).getReader();
let buffer = "", event = "";
for (;;) {
  const { value, done } = await reader.read();
  if (done) break;
  buffer += value;
  let nl;
  while ((nl = buffer.indexOf("\n")) >= 0) {
    const line = buffer.slice(0, nl);
    buffer = buffer.slice(nl + 1);
    if (line.startsWith("event: ")) event = line.slice(7);
    else if (line.startsWith("data: ")) {
      const data = line.slice(6);
      if (event === "word") console.log(JSON.parse(data)); // { word, score }
      else console.log(event, JSON.parse(data)); // done or error: the stream ends here
    }
  }
}
```

## Dictionaries endpoint

`GET https://liviu-wordfinder.azurewebsites.net/api/dictionaries` lists the dictionaries `bag.name` accepts, each with
the stone count of every letter in its bag (`"?"` is the blanks):

```json
{ "LOC5": { "A": 11, "B": 2, "C": 5, "D": 4, "...": 0, "Z": 1, "?": 2 } }
```

CORS allows `liviuraican.ro` and `www.liviuraican.ro` (http and https).

## Anagrams endpoint

`GET https://liviu-wordfinder.azurewebsites.net/api/anagrams?dictionary=LOC5&letters=casa`

Finds every dictionary word that uses **all** the given letters, plus up to 3 additional letters. Internally this is
`AllRule(MandatoryLettersRule(letters), LengthRule(N, maxAdded))`, where N is the number of letters.

| Query parameter | Required | Meaning |
| --- | --- | --- |
| `dictionary` | yes | Dictionary to search, from `GET /api/dictionaries` (case-insensitive), e.g. `LOC5`. |
| `letters` | yes | One or more letters, e.g. `casa`, with no maximum: more letters than the dictionary's longest word just return no words. Uppercased like `pattern`, diacritics kept; whitespace is ignored; anything that is not a letter is rejected. |
| `maxAdded` | no | How many letters may be added, 0 to 3. Default 3. `0` gives exact anagrams only. |
| `limit` | no | Maximum words returned, 1 to 10000. Default 2000. |

### Response

Same SSE stream as `/api/words`, except that each `word` event carries JSON:

```
event: word
data: {"word":"CASA","added":[]}

event: word
data: {"word":"ACASA","added":[4]}

event: word
data: {"word":"ABSCISA","added":[1,4,5]}

event: done
data: {"count":3,"truncated":false}
```

| Field | Meaning |
| --- | --- |
| `word` | the word in uppercase, as stored in the dictionary |
| `added` | zero-based positions in `word` of the letters added to the given ones, ascending; the added letter is `word[i]`, and `added.length` is how many were added (empty means an exact anagram). When a letter repeats, the given letters are matched left to right, so the later occurrences count as added (`CASA` + `A` → `ACASA`, position 4). |

`done` and `error` events are exactly as for `/api/words`. Words arrive in dictionary traversal order (roughly
alphabetical), not grouped by how many letters were added; sort on the client if needed.
