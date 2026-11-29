using Dictionary;
using Dictionary.Rules.Impl;

using WordFinder.Functions.Resources;

namespace WordFinder.Functions;

/// <summary>
/// Finds the dictionary words that use every given letter, plus up to <see cref="MaxAdded"/> extra letters:
/// <c>AllRule(MandatoryLettersRule(letters), LengthRule(N, maxAdded))</c>, where N is the number of letters.
/// </summary>
public static class AnagramQuery
{
    public const int MaxAdded = 3;

    public sealed record Request(DawgxDictionary Dictionary, string Letters, int MaxAdded, int Limit);

    /// <summary>One result. <paramref name="Added"/> holds the zero-based indexes of the added letters in <paramref name="Word"/>.</summary>
    public sealed record Anagram(string Word, int[] Added);

    public static Request Parse(string? dictionaryName, string? letters, string? maxAdded, string? limit)
    {
        if (string.IsNullOrWhiteSpace(dictionaryName) || !DictionaryCatalog.ByName.TryGetValue(dictionaryName.Trim(), out DawgxDictionary? dictionary))
        {
            throw new WordQuery.BadRequestException(WordQuery.Localized(Messages.UnknownDictionary, string.Join(", ", DictionaryCatalog.ByName.Keys)));
        }

        if (string.IsNullOrWhiteSpace(letters))
        {
            throw new WordQuery.BadRequestException(WordQuery.Localized(Messages.LettersRequired));
        }

        string normalized = new([.. WordQuery.Normalize(letters).Where(c => !char.IsWhiteSpace(c))]);
        if (normalized.Any(c => c is < 'A' or > 'Z'))
        {
            throw new WordQuery.BadRequestException(WordQuery.Localized(Messages.LettersOnly));
        }

        int added = string.IsNullOrWhiteSpace(maxAdded)
            ? MaxAdded
            : int.TryParse(maxAdded, out int parsedAdded) && parsedAdded is >= 0 and <= MaxAdded
                ? parsedAdded
                : throw new WordQuery.BadRequestException(WordQuery.Localized(Messages.MaxAddedOutOfRange, MaxAdded));

        int take = string.IsNullOrWhiteSpace(limit)
            ? WordQuery.DefaultLimit
            : int.TryParse(limit, out int parsedLimit) && parsedLimit is >= 1 and <= WordQuery.MaxLimit
                ? parsedLimit
                : throw new WordQuery.BadRequestException(WordQuery.Localized(Messages.LimitOutOfRange, WordQuery.MaxLimit));

        return new Request(dictionary, normalized, added, take);
    }

    /// <summary>Returns the anagrams lazily, in the order the dictionary traversal yields them (roughly alphabetical).</summary>
    public static IEnumerable<Anagram> Search(Request request, CancellationToken cancellationToken = default)
    {
        AllRule rule = new(
            new MandatoryLettersRule(request.Letters),
            new LengthRule((uint)request.Letters.Length, (uint)request.MaxAdded));

        return request.Dictionary.FindWords(rule, cancellationToken).Select(word => Describe(word, request.Letters));
    }

    /// <summary>
    /// Works out which letters of <paramref name="word"/> were added. Scanning left to right, each letter uses up
    /// one of the given letters while any remain, so when a letter repeats the later occurrences count as added.
    /// </summary>
    public static Anagram Describe(string word, string letters)
    {
        Dictionary<char, int> remaining = letters.GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        List<int> added = [];
        for (int i = 0; i < word.Length; i++)
        {
            char c = word[i];
            if (remaining.TryGetValue(c, out int left) && left > 0)
            {
                remaining[c] = left - 1;
            }
            else
            {
                added.Add(i);
            }
        }

        return new Anagram(word, [.. added]);
    }
}
