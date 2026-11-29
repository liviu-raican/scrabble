using Dictionary;
using Scrabble.Definition;
using Scrabble.Game;

using WordFinder.Functions.Resources;

namespace WordFinder.Functions;

/// <summary>Runs a WordFinder pattern search against one of the <see cref="DictionaryCatalog"/> dictionaries.</summary>
public static class WordQuery
{
    public const int DefaultLimit = 2000;
    public const int MaxLimit = 10000;
    public const int MaxPatternLength = 300;

    /// <summary>The <c>amend</c> and <c>/api/dictionaries</c> key for blanks.</summary>
    public const string BlankKey = "?";

    /// <summary>JSON body of <c>POST /api/words</c>.</summary>
    public sealed class Body
    {
        public string? Pattern { get; set; }
        public BagBody? Bag { get; set; }
        public uint? MinValue { get; set; }
        public uint? MaxValue { get; set; }
        public int? Limit { get; set; }
    }

    /// <summary>
    /// <c>name</c> picks the dictionary (and so its letter bag). <c>amend</c> maps letters to the number of those stones
    /// in the playing bag; letters it leaves out keep their full count, so <c>{}</c> is the whole bag.
    /// </summary>
    public sealed class BagBody
    {
        public string? Name { get; set; }
        public Dictionary<string, int>? Amend { get; set; }
    }

    public sealed record Request(string Pattern, DawgxDictionary Dictionary, PlayingBag Bag, uint MinValue, uint? MaxValue, int Limit);

    /// <summary>A message from <see cref="Messages"/> in the current UI culture, with its placeholders filled in.</summary>
    public static string Localized(string message, params object[] args) => string.Format(System.Globalization.CultureInfo.CurrentCulture, message, args);

    /// <summary>Validation or pattern errors that should be reported to the caller as HTTP 400.</summary>
    public sealed class BadRequestException(string message, Exception? inner = null) : Exception(message, inner);

    public static Request Parse(Body? body)
    {
        if (body is null)
        {
            throw new BadRequestException(Localized(Messages.BodyRequired));
        }

        if (string.IsNullOrWhiteSpace(body.Pattern))
        {
            throw new BadRequestException(Localized(Messages.PatternRequired));
        }

        string pattern = Normalize(body.Pattern.Trim());
        if (pattern.Length > MaxPatternLength)
        {
            throw new BadRequestException(Localized(Messages.PatternTooLong, MaxPatternLength));
        }

        uint min = body.MinValue ?? 0;
        if (body.MaxValue is not null && body.MaxValue < min)
        {
            throw new BadRequestException(Localized(Messages.MaxBelowMin));
        }

        int take = body.Limit ?? DefaultLimit;
        if (take < 1 || take > MaxLimit)
        {
            throw new BadRequestException(Localized(Messages.LimitOutOfRange, MaxLimit));
        }

        if (body.Bag is null)
        {
            throw new BadRequestException(Localized(Messages.BagRequired));
        }

        if (string.IsNullOrWhiteSpace(body.Bag.Name) || !DictionaryCatalog.ByName.TryGetValue(body.Bag.Name.Trim(), out DawgxDictionary? dictionary))
        {
            throw new BadRequestException(Localized(Messages.UnknownBagName, string.Join(", ", DictionaryCatalog.ByName.Keys)));
        }

        if (body.Bag.Amend is null)
        {
            throw new BadRequestException(Localized(Messages.AmendRequired));
        }

        PlayingBag bag = CreateBag(DictionaryCatalog.BagFor(dictionary), body.Bag.Amend);
        return new Request(pattern, dictionary, bag, min, body.MaxValue, take);
    }

    /// <summary>
    /// Validates the request eagerly (throwing <see cref="BadRequestException"/>), then returns the words lazily,
    /// in the order WordFinder yields them. Errors raised mid-search also surface as <see cref="BadRequestException"/>.
    /// </summary>
    public static IEnumerable<WordSearch.WordFinder.ScoredWord> Search(Request request, CancellationToken cancellationToken = default)
    {
        WordSearch.WordFinder finder = DictionaryCatalog.FinderFor(request.Dictionary);
        uint? range = request.MaxValue is null ? null : request.MaxValue - request.MinValue;

        IEnumerator<WordSearch.WordFinder.ScoredWord> enumerator = Wrap(() => finder.FindWords(request.Pattern, request.Bag, request.MinValue, range, cancellationToken).GetEnumerator());
        return Enumerate(enumerator);
    }

    private static IEnumerable<T> Enumerate<T>(IEnumerator<T> enumerator)
    {
        using (enumerator)
        {
            while (Wrap(enumerator.MoveNext))
            {
                yield return enumerator.Current;
            }
        }
    }

    private static T Wrap<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            throw new BadRequestException(ex.Message, ex);
        }
    }

    /// <summary>
    /// The full <paramref name="letterBag"/>, with the count of every letter named in <paramref name="amend"/> replaced.
    /// Keys are single letters (case and diacritics are normalized) or <see cref="BlankKey"/> for blanks.
    /// </summary>
    private static PlayingBag CreateBag(LetterBag letterBag, Dictionary<string, int> amend)
    {
        if (amend.Count == 0)
        {
            return new PlayingBag(letterBag);
        }

        Dictionary<char, uint> letterCounts = letterBag.Letters.ToDictionary(letter => letter.Key, letter => letter.Value.Count);
        uint blanks = letterBag.Jokers;

        foreach ((string rawKey, int count) in amend)
        {
            string key = Normalize(rawKey.Trim());
            bool isBlank = key is BlankKey or "_";
            if (!isBlank && (key.Length != 1 || !letterCounts.ContainsKey(key[0])))
            {
                throw new BadRequestException(Localized(Messages.AmendUnknownLetter, rawKey));
            }

            uint full = isBlank ? letterBag.Jokers : letterBag.Letters[key[0]].Count;
            if (count < 0 || count > full)
            {
                throw new BadRequestException(Localized(Messages.AmendCountOutOfRange, rawKey, full));
            }

            if (isBlank)
            {
                blanks = (uint)count;
            }
            else
            {
                letterCounts[key[0]] = (uint)count;
            }
        }

        List<char?> stones = [.. letterCounts.SelectMany(entry => Enumerable.Repeat<char?>(entry.Key, (int)entry.Value))];
        stones.AddRange(Enumerable.Repeat<char?>(null, (int)blanks));
        return new PlayingBag(letterBag, stones);
    }

    /// <summary>
    /// Uppercases (culture-invariant) and folds Romanian diacritics to their base letters
    /// (ă, â → A; î → I; ș, ş → S; ț, ţ → T), since the dictionary is stored without diacritics.
    /// </summary>
    public static string Normalize(string value)
    {
        string decomposed = value.Normalize(System.Text.NormalizationForm.FormD);
        System.Text.StringBuilder builder = new(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToUpperInvariant(c));
            }
        }

        return builder.ToString().Normalize(System.Text.NormalizationForm.FormC);
    }
}
