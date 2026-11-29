using Dictionary;
using Scrabble.Definition;

namespace Scrabble.DE
{
    public static class GermanGame
    {
        public static readonly LetterBag Bag = new(
            new Dictionary<char, LetterDefinition>()
            {
                ['A'] = new(5, 1),
                ['Ä'] = new(1, 6),
                ['B'] = new(2, 3),
                ['C'] = new(2, 4),
                ['D'] = new(4, 1),
                ['E'] = new(15, 1),
                ['F'] = new(2, 4),
                ['G'] = new(3, 2),
                ['H'] = new(4, 2),
                ['I'] = new(6, 1),
                ['J'] = new(1, 6),
                ['K'] = new(2, 4),
                ['L'] = new(3, 2),
                ['M'] = new(4, 3),
                ['N'] = new(9, 1),
                ['O'] = new(3, 2),
                ['Ö'] = new(1, 8),
                ['P'] = new(1, 4),
                ['Q'] = new(1, 10),
                ['R'] = new(6, 1),
                ['S'] = new(7, 1),
                ['T'] = new(6, 1),
                ['U'] = new(6, 1),
                ['Ü'] = new(1, 6),
                ['V'] = new(1, 6),
                ['W'] = new(1, 3),
                ['X'] = new(1, 8),
                ['Y'] = new(1, 10),
                ['Z'] = new(1, 3)
            },
            2
            );

        public static readonly DawgxDictionary Dictionary = new(LoadDictionaryBytes());

        private static byte[] LoadDictionaryBytes()
        {
            using Stream stream = typeof(GermanGame).Assembly.GetManifestResourceStream("dictionary.dawgx")
                ?? throw new InvalidOperationException(Resources.Messages.DictionaryResourceMissing);
            using MemoryStream memoryStream = new();
            stream.CopyTo(memoryStream);
            return memoryStream.ToArray();
        }
    }
}
