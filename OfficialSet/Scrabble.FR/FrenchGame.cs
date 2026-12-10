using Dictionary;
using Scrabble.Definition;

namespace Scrabble.ODS9
{
    public static class FrenchGame
    {
        public static readonly LetterBag Bag = new(
            new Dictionary<char, LetterDefinition>()
            {
                ['A'] = new(9, 1),
                ['B'] = new(2, 3),
                ['C'] = new(2, 3),
                ['D'] = new(3, 2),
                ['E'] = new(15, 1),
                ['F'] = new(2, 4),
                ['G'] = new(2, 2),
                ['H'] = new(2, 4),
                ['I'] = new(8, 1),
                ['J'] = new(1, 8),
                ['K'] = new(1, 10),
                ['L'] = new(5, 1),
                ['M'] = new(3, 2),
                ['N'] = new(6, 1),
                ['O'] = new(6, 1),
                ['P'] = new(2, 3),
                ['Q'] = new(1, 8),
                ['R'] = new(6, 1),
                ['S'] = new(6, 1),
                ['T'] = new(6, 1),
                ['U'] = new(6, 1),
                ['V'] = new(2, 4),
                ['W'] = new(1, 10),
                ['X'] = new(1, 10),
                ['Y'] = new(1, 10),
                ['Z'] = new(1, 10)
            },
            2
            );

        private static readonly Lazy<DawgxDictionary> lazyDictionary = new(() => new(LoadDictionaryBytes()));

        /// <summary>Loaded on first use, so <see cref="Bag"/> works without loading (or failing to load) the dictionary.</summary>
        public static DawgxDictionary Dictionary => lazyDictionary.Value;

        private static byte[] LoadDictionaryBytes()
        {
            using Stream stream = typeof(FrenchGame).Assembly.GetManifestResourceStream("dictionary.dawgx")
                ?? throw new InvalidOperationException(Resources.Messages.DictionaryResourceMissing);
            using MemoryStream memoryStream = new();
            stream.CopyTo(memoryStream);
            return memoryStream.ToArray();
        }
    }
}
