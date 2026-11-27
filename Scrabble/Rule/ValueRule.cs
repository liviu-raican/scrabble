using Dictionary.Rules;
using Scrabble.Game;
using System.Collections.Immutable;

namespace Scrabble.Rule
{
    public class ValueRule(PlayingBag bag, uint minValue = 0, uint? valueRange = null) : IRule
    {
        public RuleState? StartingState { get; } = Processor.GetRuleState(minValue, valueRange, 0, bag);

        public RuleProcessor GetProcessor()
        {
            return new Processor(bag, minValue, valueRange);
        }

        private class Processor(PlayingBag bag, uint minValue, uint? valueRange) : RuleProcessor(GetRuleState(minValue, valueRange, 0, bag) ?? throw new ArgumentException("Letter bag cannot fulfill value range"))
        {
            internal static RuleState? GetRuleState(uint minValue, uint? valueRange, uint currentValue, PlayingBag bag)
            {
                uint maxValue = valueRange == null ? uint.MaxValue : minValue + valueRange.Value;
                if (currentValue > maxValue || currentValue + bag.TotalValue < minValue)
                {
                    return null;
                }

                if (currentValue + bag.TotalValue == minValue)
                {
                    return new(bag.TotalStones, 0);
                }

                ImmutableSortedDictionary<uint, uint> stoneCountByValue = bag.StoneCountByValue;

                uint goingValue;
                uint minChars = 0;
                if (currentValue < minValue)
                {
                    goingValue = currentValue;
                    foreach (var kvp in stoneCountByValue.Reverse())
                    {
                        if (kvp.Key == 0)
                        {
                            break;
                        }

                        if (currentValue + kvp.Key > maxValue)
                        {
                            continue;
                        }

                        uint needed = (uint)Math.Ceiling((minValue - goingValue) / (double)kvp.Key);
                        if (needed > kvp.Value)
                        {
                            goingValue += kvp.Key * kvp.Value;
                            minChars += kvp.Value;
                        }
                        else
                        {
                            goingValue += kvp.Key * needed;
                            minChars += needed;
                            break;
                        }
                    }

                    if (goingValue < minValue)
                    {
                        return null;
                    }
                }

                uint maxChars;

                if (currentValue + bag.TotalValue <= maxValue)
                {
                    maxChars = bag.TotalStones;
                }
                else
                {
                    maxChars = 0;
                    goingValue = currentValue;
                    foreach (var kvp in stoneCountByValue)
                    {
                        if (kvp.Key == 0)
                        {
                            maxChars += kvp.Value;
                            continue;
                        }

                        uint fitting = (uint)Math.Floor((maxValue - goingValue) / (double)kvp.Key);
                        if (fitting > kvp.Value)
                        {
                            goingValue += kvp.Key * kvp.Value;
                            maxChars += kvp.Value;
                        }
                        else
                        {
                            maxChars += fitting;
                            break;
                        }
                    }
                }

                return new(minChars, maxChars - minChars);
            }

            private readonly Stack<char?> history = [];
            private readonly PlayingBag ownBag = new(bag);

            protected override RuleState? AddChar(char c)
            {
                RuleState? state;

                if (ownBag.GetStoneCount(c) == 0)
                {
                    if (ownBag.GetStoneCount(null) == 0)
                    {
                        return null;
                    }

                    ownBag.ExtractStone(null);

                    state = GetRuleState(minValue, valueRange, bag.TotalValue - ownBag.TotalValue, ownBag);

                    if (state == null)
                    {
                        ownBag.InsertStone(null);
                    }
                    else
                    {
                        history.Push(null);
                    }
                    return state;
                }

                ownBag.ExtractStone(c);

                state = GetRuleState(minValue, valueRange, bag.TotalValue - ownBag.TotalValue, ownBag);

                if (state == null)
                {
                    ownBag.InsertStone(c);
                }
                else
                {
                    history.Push(c);
                }
                return state;
            }

            protected override void Undo()
            {
                ownBag.InsertStone(history.Pop());
            }
        }
    }
}
