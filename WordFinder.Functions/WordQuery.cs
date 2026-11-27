using System.Diagnostics;
using Scrabble.Game;
using Scrabble.RO;

namespace WordFinder.Functions;

/// <summary>Runs a WordFinder pattern search against the Romanian dictionary.</summary>
public static class WordQuery
{
    public const int DefaultLimit = 200;
    public const int MaxLimit = 2000;
    public const int MaxPatternLength = 300;
    public static readonly TimeSpan TimeBudget = TimeSpan.FromSeconds(10);

    private static readonly WordSearch.WordFinder Finder = new(RomanianGame.Dictionary);

    public sealed record Request(string Pattern, string? Letters, uint MinValue, uint? MaxValue, int Limit);

    public sealed record Result(string Pattern, string? Letters, int Count, bool Truncated, IReadOnlyList<string> Words);

    /// <summary>Validation or pattern errors that should be reported to the caller as HTTP 400.</summary>
    public sealed class BadRequestException(string message, Exception? inner = null) : Exception(message, inner);

    public static Request Parse(string? pattern, string? letters, string? minValue, string? maxValue, string? limit)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            throw new BadRequestException("Query parameter 'pattern' is required.");
        }

        pattern = pattern.Trim();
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

        letters = string.IsNullOrWhiteSpace(letters) ? null : letters.Trim().ToUpperInvariant();
        return new Request(pattern, letters, min, max, take);
    }

    public static Result Run(Request request)
    {
        PlayingBag bag = CreateBag(request.Letters);
        uint? range = request.MaxValue is null ? null : request.MaxValue - request.MinValue;

        List<string> words = [];
        bool truncated = false;
        Stopwatch stopwatch = Stopwatch.StartNew();
        try
        {
            foreach (string word in Finder.FindWords(request.Pattern, bag, request.MinValue, range))
            {
                if (words.Count == request.Limit || stopwatch.Elapsed > TimeBudget)
                {
                    truncated = true;
                    break;
                }

                words.Add(word);
            }
        }
        catch (FormatException ex)
        {
            throw new BadRequestException(ex.Message, ex);
        }
        catch (ArgumentException ex)
        {
            throw new BadRequestException(ex.Message, ex);
        }

        return new Result(request.Pattern, request.Letters, words.Count, truncated, words);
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
