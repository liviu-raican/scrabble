using Scrabble.Game;
using Scrabble.RO;

namespace WordFinder.Functions;

/// <summary>Runs a WordFinder pattern search against the Romanian dictionary.</summary>
public static class WordQuery
{
    public const int DefaultLimit = 2000;
    public const int MaxLimit = 10000;
    public const int MaxPatternLength = 300;

    private static readonly WordSearch.WordFinder Finder = new(RomanianGame.Dictionary);

    public sealed record Request(string Pattern, string? Letters, uint MinValue, uint? MaxValue, int Limit);

    /// <summary>Validation or pattern errors that should be reported to the caller as HTTP 400.</summary>
    public sealed class BadRequestException(string message, Exception? inner = null) : Exception(message, inner);

    public static Request Parse(string? pattern, string? letters, string? minValue, string? maxValue, string? limit)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            throw new BadRequestException("Query parameter 'pattern' is required.");
        }

        pattern = Normalize(pattern.Trim());
        if (pattern.Length > MaxPatternLength)
        {
            throw new BadRequestException($"'pattern' must be at most {MaxPatternLength} characters.");
        }

        uint min = ParseUInt(minValue, "minValue") ?? 0;
        uint? max = ParseUInt(maxValue, "maxValue");
        if (max is not null && max < min)
        {
            throw new BadRequestException("'maxValue' cannot be lower than 'minValue'.");
        }

        int take = (int?)ParseUInt(limit, "limit") ?? DefaultLimit;
        if (take < 1 || take > MaxLimit)
        {
            throw new BadRequestException($"'limit' must be between 1 and {MaxLimit}.");
        }

        letters = string.IsNullOrWhiteSpace(letters) ? null : Normalize(letters.Trim());
        return new Request(pattern, letters, min, max, take);
    }

    /// <summary>
    /// Validates the request eagerly (throwing <see cref="BadRequestException"/>), then returns the words lazily,
    /// in the order WordFinder yields them. Errors raised mid-search also surface as <see cref="BadRequestException"/>.
    /// </summary>
    public static IEnumerable<string> Search(Request request, CancellationToken cancellationToken = default)
    {
        PlayingBag bag = CreateBag(request.Letters);
        uint? range = request.MaxValue is null ? null : request.MaxValue - request.MinValue;

        IEnumerator<string> enumerator = Wrap(() => Finder.FindWords(request.Pattern, bag, request.MinValue, range, cancellationToken).GetEnumerator());
        return Enumerate(enumerator);
    }

    private static IEnumerable<string> Enumerate(IEnumerator<string> enumerator)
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
    /// No letters means the full Romanian bag. Otherwise each character is a stone, with '?' or '_' as a blank.
    /// </summary>
    private static PlayingBag CreateBag(string? letters)
    {
        if (letters is null)
        {
            return new PlayingBag(RomanianGame.Bag);
        }

        List<char?> stones = [.. letters.Where(c => !char.IsWhiteSpace(c)).Select(c => c is '?' or '_' ? (char?)null : c)];
        try
        {
            return new PlayingBag(RomanianGame.Bag, stones);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new BadRequestException("'letters' contains stones that are not available in the Romanian bag.", ex);
        }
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

    private static uint? ParseUInt(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return uint.TryParse(value, out uint parsed)
            ? parsed
            : throw new BadRequestException($"'{name}' must be a non-negative integer.");
    }
}
