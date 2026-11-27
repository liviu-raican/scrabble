namespace Scrabble.Definition
{
    public record LetterBag(IReadOnlyDictionary<char, LetterDefinition> Letters, uint Jokers);
}
