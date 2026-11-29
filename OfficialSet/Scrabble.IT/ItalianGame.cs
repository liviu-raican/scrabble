using Dictionary;
using Scrabble.Definition;

namespace Scrabble.IT
{
    public static class ItalianGame
    {
        public static readonly LetterBag Bag = new(
            new Dictionary<char, LetterDefinition>()
            {
                ['A'] = new(14, 1),
                ['B'] = new(3, 5),
                ['C'] = new(6, 2),
                ['D'] = new(3, 5),
                ['E'] = new(11, 1),
                ['F'] = new(3, 5),
                ['G'] = new(2, 8),
                ['H'] = new(2, 8),
                ['I'] = new(12, 1),
                ['L'] = new(5, 3),
                ['M'] = new(5, 3),
                ['N'] = new(5, 3),
                ['O'] = new(15, 1),
                ['P'] = new(3, 5),
                ['Q'] = new(1, 10),
                ['R'] = new(6, 2),
                ['S'] = new(6, 2),
                ['T'] = new(6, 2),
                ['U'] = new(5, 3),
                ['V'] = new(3, 5),
                ['Z'] = new(2, 8)
            },
            2
            );

        public static readonly DawgxDictionary Dictionary = new(LoadDictionaryBytes());

        private static byte[] LoadDictionaryBytes()
        {
            using Stream stream = typeof(ItalianGame).Assembly.GetManifestResourceStream("dictionary.dawgx")
                ?? throw new InvalidOperationException(Resources.Messages.DictionaryResourceMissing);
            using MemoryStream memoryStream = new();
            stream.CopyTo(memoryStream);
            return memoryStream.ToArray();
        }
    }
}
