using System.Collections.Concurrent;
using Dictionary;
using Scrabble.Definition;
using Scrabble.DE;
using Scrabble.ES;
using Scrabble.IT;
using Scrabble.ODS9;
using Scrabble.RO;
using Scrabble.UK;
using Scrabble.US;

namespace WordFinder.Functions;

/// <summary>
/// The dictionaries the API can search, by public name, and the letter bag each one is played with.
/// Dictionaries load on first use, so one that fails to load doesn't affect the others or <c>/api/dictionaries</c>.
/// </summary>
public static class DictionaryCatalog
{
    private sealed record Entry(LetterBag Bag, Func<DawgxDictionary> Load);

    /// <summary>Public name → dictionary loader and letter bag, in the order the API lists them.</summary>
    private static readonly IReadOnlyDictionary<string, Entry> Entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase)
    {
        ["LOC5"] = new(RomanianGame.Bag, () => RomanianGame.Dictionary),
        ["ODS9"] = new(FrenchGame.Bag, () => FrenchGame.Dictionary),
        ["UK"] = new(EnglishUKGame.Bag, () => EnglishUKGame.Dictionary),
        ["US"] = new(EnglishUSGame.Bag, () => EnglishUSGame.Dictionary),
        ["ES"] = new(SpanishGame.Bag, () => SpanishGame.Dictionary),
        ["IT"] = new(ItalianGame.Bag, () => ItalianGame.Dictionary),
        ["DE"] = new(GermanGame.Bag, () => GermanGame.Dictionary),
    };

    /// <summary>Dictionary → the letter bag a game with that dictionary uses (filled as dictionaries load).</summary>
    private static readonly ConcurrentDictionary<DawgxDictionary, LetterBag> Bags = new(ReferenceEqualityComparer.Instance);

    private static readonly ConcurrentDictionary<DawgxDictionary, WordSearch.WordFinder> Finders = new(ReferenceEqualityComparer.Instance);

    /// <summary>The public dictionary names, in order.</summary>
    public static IEnumerable<string> Names => Entries.Keys;

    /// <summary>The letter bag of a named dictionary, without loading the dictionary.</summary>
    public static LetterBag BagFor(string name) => Entries[name].Bag;

    /// <summary>
    /// Looks up and loads a dictionary by name. Returns false for an unknown name; throws
    /// <see cref="WordQuery.BadRequestException"/> if the dictionary exists but cannot be loaded.
    /// </summary>
    public static bool TryGet(string name, out DawgxDictionary dictionary)
    {
        if (!Entries.TryGetValue(name.Trim(), out Entry? entry))
        {
            dictionary = null!;
            return false;
        }

        try
        {
            dictionary = entry.Load();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new WordQuery.BadRequestException(WordQuery.Localized(Resources.Messages.DictionaryUnavailable, name.Trim().ToUpperInvariant()), ex);
        }

        Bags.TryAdd(dictionary, entry.Bag);
        return true;
    }

    public static LetterBag BagFor(DawgxDictionary dictionary) => Bags[dictionary];

    public static WordSearch.WordFinder FinderFor(DawgxDictionary dictionary) => Finders.GetOrAdd(dictionary, d => new WordSearch.WordFinder(d));
}
