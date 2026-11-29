using Dictionary;
using Scrabble.Definition;

namespace Scrabble.ES
{
    public static class SpanishGame
    {
        // The official Spanish set has CH, LL and RR tiles. The dictionary spells them as two letters,
        // so each digraph tile is split into its letters: CH adds one C and one H, LL two Ls, RR two Rs.
        public static readonly LetterBag Bag = new(
            new Dictionary<char, LetterDefinition>()
            {
                ['A'] = new(12, 1),
                ['B'] = new(2, 3),
                ['C'] = new(5, 3),
                ['D'] = new(5, 2),
                ['E'] = new(12, 1),
                ['F'] = new(1, 4),
                ['G'] = new(2, 2),
                ['H'] = new(3, 4),
                ['I'] = new(6, 1),
                ['J'] = new(1, 8),
                ['L'] = new(6, 1),
                ['M'] = new(2, 3),
                ['N'] = new(5, 1),
                ['Ñ'] = new(1, 8),
                ['O'] = new(9, 1),
                ['P'] = new(2, 3),
                ['Q'] = new(1, 5),
                ['R'] = new(7, 1),
                ['S'] = new(6, 1),
                ['T'] = new(4, 1),
                ['U'] = new(5, 1),
                ['V'] = new(1, 4),
                ['X'] = new(1, 8),
                ['Y'] = new(1, 4),
                ['Z'] = new(1, 10)
            },
            2
            );

        private static readonly Lazy<DawgxDictionary> lazyDictionary = new(() => new(LoadDictionaryBytes()));

        /// <summary>Loaded on first use, so <see cref="Bag"/> works without loading (or failing to load) the dictionary.</summary>
        public static DawgxDictionary Dictionary => lazyDictionary.Value;

        private static byte[] LoadDictionaryBytes()
        {
            using Stream stream = typeof(SpanishGame).Assembly.GetManifestResourceStream("dictionary.dawgx")
                ?? throw new InvalidOperationException(Resources.Messages.DictionaryResourceMissing);
            using MemoryStream memoryStream = new();
            stream.CopyTo(memoryStream);
            return memoryStream.ToArray();
        }
    }
}
