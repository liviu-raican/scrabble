using Dictionary;
using Scrabble.Definition;

namespace Scrabble.US
{
    public static class EnglishUSGame
    {
        public static readonly LetterBag Bag = new(
            new Dictionary<char, LetterDefinition>()
            {
                ['A'] = new(9, 1),
                ['B'] = new(2, 3),
                ['C'] = new(2, 3),
                ['D'] = new(4, 2),
                ['E'] = new(12, 1),
                ['F'] = new(2, 4),
                ['G'] = new(3, 2),
                ['H'] = new(2, 4),
                ['I'] = new(9, 1),
                ['J'] = new(1, 8),
                ['K'] = new(1, 5),
                ['L'] = new(4, 1),
                ['M'] = new(2, 3),
                ['N'] = new(6, 1),
                ['O'] = new(8, 1),
                ['P'] = new(2, 3),
                ['Q'] = new(1, 10),
                ['R'] = new(6, 1),
                ['S'] = new(4, 1),
                ['T'] = new(6, 1),
                ['U'] = new(4, 1),
                ['V'] = new(2, 4),
                ['W'] = new(2, 4),
                ['X'] = new(1, 8),
                ['Y'] = new(2, 4),
                ['Z'] = new(1, 10)
            },
            2
            );

        private static readonly Lazy<DawgxDictionary> lazyDictionary = new(() => new(LoadDictionaryBytes()));

        /// <summary>Loaded on first use, so <see cref="Bag"/> works without loading (or failing to load) the dictionary.</summary>
        public static DawgxDictionary Dictionary => lazyDictionary.Value;

        private static byte[] LoadDictionaryBytes()
        {
            using Stream stream = typeof(EnglishUSGame).Assembly.GetManifestResourceStream("dictionary.dawgx")
                ?? throw new InvalidOperationException(Resources.Messages.DictionaryResourceMissing);
            using MemoryStream memoryStream = new();
            stream.CopyTo(memoryStream);
            return memoryStream.ToArray();
        }
    }
}
