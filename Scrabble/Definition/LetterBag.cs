namespace Scrabble.Definition
{
    public record LetterBag(IReadOnlyDictionary<char, LetterDefinition> Letters, uint Jokers)
    {
        public uint TotalStones { get; } = (uint)Letters.Values.Sum(l => l.Count) + Jokers;
        public uint TotalValue { get; } = (uint)Letters.Values.Sum(l => l.Count * l.Value);
    }
}
