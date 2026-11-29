using Dictionary;
using Scrabble.Definition;
using Scrabble.RO;

namespace WordFinder.Functions;

/// <summary>The dictionaries the API can search, by public name, and the letter bag each one is played with.</summary>
public static class DictionaryCatalog
{
    /// <summary>Public name → dictionary. Names are matched case-insensitively.</summary>
    public static readonly IReadOnlyDictionary<string, DawgxDictionary> ByName =
        new Dictionary<string, DawgxDictionary>(StringComparer.OrdinalIgnoreCase)
        {
            ["LOC5"] = RomanianGame.Dictionary,
        };

    /// <summary>Dictionary → the letter bag a game with that dictionary uses.</summary>
    private static readonly Dictionary<DawgxDictionary, LetterBag> Bags = new(ReferenceEqualityComparer.Instance)
    {
        [RomanianGame.Dictionary] = RomanianGame.Bag,
    };

    private static readonly Dictionary<DawgxDictionary, WordSearch.WordFinder> Finders = new(ReferenceEqualityComparer.Instance)
    {
        [RomanianGame.Dictionary] = new(RomanianGame.Dictionary),
    };

    public static LetterBag BagFor(DawgxDictionary dictionary) => Bags[dictionary];

    public static WordSearch.WordFinder FinderFor(DawgxDictionary dictionary) => Finders[dictionary];
}
