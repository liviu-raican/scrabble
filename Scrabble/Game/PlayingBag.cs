using Scrabble.Definition;
using System.Collections.Immutable;

namespace Scrabble.Game
{
    public class PlayingBag
    {
        private readonly LetterBag fullBag;
        private readonly Dictionary<char, uint> letters;
        private readonly ImmutableSortedDictionary<uint, uint>.Builder stoneCountByValueBuilder;

        private uint jokers;

        public LetterBag FullBag => fullBag;
        public uint TotalStones { get; private set; }
        public uint TotalValue { get; private set; }
        public ImmutableSortedDictionary<uint, uint> StoneCountByValue => stoneCountByValueBuilder.ToImmutable();

        public PlayingBag(LetterBag fullBag)
        {
            this.fullBag = fullBag;
            
            letters = fullBag.Letters.ToDictionary(l => l.Key, l => l.Value.Count);
            jokers = fullBag.Jokers;
            stoneCountByValueBuilder = fullBag.Letters.Values.Append(new LetterDefinition(fullBag.Jokers, 0))
                .GroupBy(d => d.Value, d => d.Count)
                .ToImmutableSortedDictionary(g => g.Key, g => (uint)g.Sum(g => g)).ToBuilder();

            TotalStones = (fullBag.Letters.Count > 0 ? (uint)fullBag.Letters.Sum(l => l.Value.Count) : 0) + fullBag.Jokers;
            TotalValue = fullBag.Letters.Count > 0 ? (uint)fullBag.Letters.Sum(l => l.Value.Count * l.Value.Value) : 0;
        }

        public PlayingBag(LetterBag fullBag, List<char?> startingStones)
        {
            this.fullBag = fullBag;

            jokers = (uint)startingStones.Count(c => c is null);
            var letterMap = jokers > fullBag.Jokers ? null : startingStones.OfType<char>().GroupBy(c => c).ToDictionary(g => g.Key, g => (fullBag.Letters.TryGetValue(g.Key, out LetterDefinition? definition) ? definition : null, g.Count()));
            if (letterMap == null || letterMap.Any(entry => entry.Value.Item1 == null || entry.Value.Item1.Count < entry.Value.Item2))
            {
                throw new Exception(Resources.Messages.StonesNotAvailable);
            }

            letters = letterMap.ToDictionary(g => g.Key, g => (uint)g.Value.Item2);

            stoneCountByValueBuilder = letterMap
                .GroupBy(entry => entry.Value.Item1!.Value, entry => entry.Value.Item2)
                .ToImmutableSortedDictionary(g => g.Key, g => (uint)g.Sum()).ToBuilder();
            stoneCountByValueBuilder.Add(0, jokers);

            TotalStones = (uint)startingStones.Count;
            TotalValue = (uint)stoneCountByValueBuilder.Sum(entry => entry.Key * entry.Value);
        }

        public PlayingBag(LetterBag fullBag, HashSet<char?> startingLetters)
        {
            this.fullBag = fullBag;

            jokers = startingLetters.Contains(null) ? 1 : 0u;
            var letterMap = jokers > fullBag.Jokers ? null : startingLetters.OfType<char>().ToDictionary(c => c, c => fullBag.Letters.TryGetValue(c, out LetterDefinition? definition) ? definition : null);
            if (letterMap == null || letterMap.Any(entry => entry.Value is null))
            {
                throw new Exception(Resources.Messages.StonesNotAvailable);
            }

            letters = letterMap.ToDictionary(entry => entry.Key, entry => entry.Value!.Count);

            stoneCountByValueBuilder = letterMap
                .GroupBy(entry => entry.Value!.Value, entry => entry.Value!.Count)
                .ToImmutableSortedDictionary(g => g.Key, g => (uint)g.Sum(g => g)).ToBuilder();
            stoneCountByValueBuilder.Add(0, jokers);

            TotalStones = (uint)letterMap.Sum(entry => entry.Value!.Count);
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

            stoneCountByValueBuilder[value] = (stoneCountByValueBuilder.TryGetValue(value, out uint valueCount) ? valueCount : 0) + 1;
            TotalStones++;
            return true;
        }

        public void EliminateLetters(HashSet<char?> lettersToEliminate)
        {
            foreach (char? letter in lettersToEliminate)
            {
                if (letter is null)
                {
                    stoneCountByValueBuilder.Remove(0);
                    TotalStones -= jokers;
                    jokers = 0;
                }
                else
                {
                    if (letters.TryGetValue((char)letter, out uint letterCount))
                    {
                        TotalStones -= letterCount;
                        letters.Remove((char)letter);

                        uint value = fullBag.Letters[(char)letter].Value;
                        TotalValue -= value * letterCount;

                        uint valueCount = stoneCountByValueBuilder[value];
                        if (valueCount > letterCount)
                        {
                            stoneCountByValueBuilder[value] = valueCount - letterCount;
                        }
                        else
                        {
                            stoneCountByValueBuilder.Remove(value);
                        }
                    }
                }
                
            }
        }

        private void RemoveLetter(char letter, uint knownCount)
        {
            TotalStones--;

            if (knownCount == 1)
            {
                letters.Remove(letter);
            }
            else
            {
                letters[letter] = knownCount - 1;
            }

            uint value = fullBag.Letters[letter].Value;
            TotalValue -= value;
            uint valueCount = stoneCountByValueBuilder[value];
            if (valueCount == 1)
            {
                stoneCountByValueBuilder.Remove(value);
            }
            else
            {
                stoneCountByValueBuilder[value] = valueCount - 1;
            }
        }

        private void RemoveJoker()
        {
            jokers--;
            TotalStones--;
            if (jokers > 0)
            {
                stoneCountByValueBuilder[0] = jokers;
            }
            else
            {
                stoneCountByValueBuilder.Remove(0);
            }
        }
    }
}
