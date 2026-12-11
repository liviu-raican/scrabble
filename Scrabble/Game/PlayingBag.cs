using Scrabble.Definition;
using System.Collections.Immutable;

namespace Scrabble.Game
{
    public class PlayingBag
    {
        private readonly LetterBag fullBag;
        private readonly Dictionary<char, uint> letters;
        private readonly ImmutableDictionary<uint, uint>.Builder stoneCountByValueBuilder;

        private uint jokers;

        public LetterBag FullBag => fullBag;
        public uint TotalStones { get; private set; }
        public uint TotalValue { get; private set; }
        public ImmutableDictionary<uint, uint> StoneCountByValue => stoneCountByValueBuilder.ToImmutable();

        public PlayingBag(LetterBag fullBag)
        {
            this.fullBag = fullBag;
            
            letters = fullBag.Letters.ToDictionary(l => l.Key, l => l.Value.Count);
            jokers = fullBag.Jokers;
            stoneCountByValueBuilder = fullBag.Letters
                .Select(l => l.Value)
                .Append(new LetterDefinition(jokers, 0))
                .GroupBy(d => d.Value, d => d.Count)
                .ToImmutableDictionary(g => g.Key, g => (uint)g.Sum(g => g))
                .ToBuilder();

            TotalStones = fullBag.TotalStones;
            TotalValue = fullBag.TotalValue;
        }

        public PlayingBag(LetterBag fullBag, List<char?> startingStones)
        {
            this.fullBag = fullBag;

            Dictionary<char, (LetterDefinition? Definition, uint Count)>? letterMap;
            jokers = (uint)startingStones.Count(c => c is null);
            if (jokers > fullBag.Jokers)
            {
                letterMap = null;
            }
            else
            {
                Dictionary<char, uint> counts = startingStones.OfType<char>().GroupBy(c => c).ToDictionary(g => g.Key, g => (uint)g.Count());
                letterMap = fullBag.Letters.Keys
                    .Union(counts.Keys)
                    .ToDictionary(c => c, c => (fullBag.Letters.TryGetValue(c, out LetterDefinition? definition) ? definition : null, counts.TryGetValue(c, out uint count) ? count : 0));
            }

            if (letterMap == null || letterMap.Any(entry => entry.Value.Definition == null || entry.Value.Definition.Count < entry.Value.Count))
            {
                throw new Exception(Resources.Messages.StonesNotAvailable);
            }

            letters = letterMap.ToDictionary(g => g.Key, g => g.Value.Count);

            stoneCountByValueBuilder = letterMap
                .Select(entry => new LetterDefinition(entry.Value.Count, entry.Value.Definition!.Value))
                .Append(new(jokers, 0))
                .GroupBy(entry => entry.Value, entry => entry.Count)
                .ToImmutableDictionary(g => g.Key, g => (uint)g.Sum(g => g))
                .ToBuilder();

            TotalStones = (uint)startingStones.Count;
            TotalValue = (uint)stoneCountByValueBuilder.Sum(entry => entry.Key * entry.Value);
        }

        public PlayingBag(LetterBag fullBag, HashSet<char?> startingLetters)
        {
            this.fullBag = fullBag;

            jokers = startingLetters.Contains(null) ? fullBag.Jokers : 0;

            Dictionary<char, (LetterDefinition Definition, bool Present)> letterMap = fullBag.Letters
                .ToDictionary(c => c.Key, c => (c.Value, startingLetters.Contains(c.Key)));
    
            letters = letterMap.ToDictionary(c => c.Key, c => c.Value.Present ? c.Value.Definition.Count : 0);

            stoneCountByValueBuilder = letterMap
                .Select(entry => new LetterDefinition(entry.Value.Present ? entry.Value.Definition.Count : 0, entry.Value.Definition.Value))
                .Append(new(jokers, 0))
                .GroupBy(entry => entry.Value, entry => entry.Count)
                .ToImmutableDictionary(g => g.Key, g => (uint)g.Sum(g => g))
                .ToBuilder();

            TotalStones = (uint)letters.Sum(entry => entry.Value) + jokers;
            TotalValue = (uint)stoneCountByValueBuilder.Sum(entry => entry.Key * entry.Value);
        }

        public PlayingBag(PlayingBag bagToClone)
        {
            fullBag = bagToClone.FullBag;

            letters = new(bagToClone.letters);
            stoneCountByValueBuilder = bagToClone.StoneCountByValue.ToBuilder();
            jokers = bagToClone.jokers;

            TotalStones = bagToClone.TotalStones;
            TotalValue = bagToClone.TotalValue;
        }

        public uint GetStoneCount(char? letter)
        {
            return letter == null ? jokers : (letters.TryGetValue((char)letter, out uint count) ? count : 0);
        }

        public bool HasStones(IEnumerable<char?> stones)
        {
            Dictionary<char, uint> stoneCounts = [];
            uint jokerCount = 0;
            foreach (char? stone in stones)
            {
                if (stone == null)
                {
                    jokerCount++;
                }
                else
                {
                    if (stoneCounts.ContainsKey((char)stone))
                    {
                        stoneCounts[(char)stone]++;
                    }
                    else
                    {
                        stoneCounts[(char)stone] = 1;
                    }
                }
            }
            foreach (var entry in stoneCounts)
            {
                if (GetStoneCount(entry.Key) < entry.Value)
                {
                    return false;
                }
            }
            return GetStoneCount(null) >= jokerCount;
        }

        public bool ExtractStone(char? letter)
        {
            if (letter == null)
            {
                if (jokers > 0)
                {
                    RemoveJoker();

                    return true;
                }
                return false;
            }
            else
            {
                if (letters.TryGetValue((char)letter, out uint count) && count > 0)
                {
                    RemoveLetter((char)letter, count);

                    return true;
                }
                return false;
            }
        }

        public List<char?> ExtractRandomGroup(uint size)
        {
            if (TotalStones < size)
            {
                throw new ArgumentException(Resources.Messages.NotEnoughStones, nameof(size));
            }

            List<char?> extracted = [];

            Random random = new();
            for (int i = 0; i < size; i++)
            {
                int stoneIndex = random.Next((int)TotalStones);

                if (stoneIndex < jokers)
                {
                    RemoveJoker();
                    extracted.Add(null);

                    continue;
                }

                uint count = jokers;
                var letterEntry = letters.First(entry => (count += entry.Value) > stoneIndex);

                RemoveLetter(letterEntry.Key, letterEntry.Value);
                extracted.Add(letterEntry.Key);
            }

            return extracted;
        }

        public bool InsertStone(char? letter)
        {
            uint value;
            if (letter == null)
            {
                if (fullBag.Jokers > jokers)
                {
                    jokers++;
                    value = 0;
                }
                else
                {
                    return false;
                }
            }
            else
            {
                if (!fullBag.Letters.TryGetValue((char)letter, out LetterDefinition? definition))
                {
                    return false;
                }

                if (!letters.TryGetValue((char)letter, out uint letterCount))
                {
                    letterCount = 0;
                }

                if (letterCount >= definition.Count)
                {
                    return false;
                }
                letters[(char)letter] = letterCount + 1;

                value = definition.Value;
                TotalValue += value;
            }

            stoneCountByValueBuilder[value]++;
            TotalStones++;
            return true;
        }

        public void EliminateLetters(HashSet<char?> lettersToEliminate)
        {
            foreach (char? letter in lettersToEliminate)
            {
                if (letter is null)
                {
                    if (jokers > 0)
                    {
                        stoneCountByValueBuilder[0] = 0;
                        TotalStones -= jokers;
                        jokers = 0;
                    }
                }
                else
                {
                    if (letters.TryGetValue((char)letter, out uint letterCount) && letterCount > 0)
                    {
                        TotalStones -= letterCount;
                        letters[(char)letter] = 0;

                        uint value = fullBag.Letters[(char)letter].Value;
                        TotalValue -= value * letterCount;

                        stoneCountByValueBuilder[value] -= letterCount;
                    }
                }
                
            }
        }

        private void RemoveLetter(char letter, uint knownCount)
        {
            TotalStones--;

            letters[letter] = knownCount - 1;

            uint value = fullBag.Letters[letter].Value;
            TotalValue -= value;
            stoneCountByValueBuilder[value]--;
        }

        private void RemoveJoker()
        {
            jokers--;
            TotalStones--;
            stoneCountByValueBuilder[0] = jokers;
        }
    }
}
