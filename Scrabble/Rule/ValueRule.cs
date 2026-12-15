using Dictionary.Rules;
using Scrabble.Definition;
using Scrabble.Game;

namespace Scrabble.Rule
{
    public class ValueRule(PlayingBag bag, uint outsideStonesAllowed, uint minValue = 0, uint? valueRange = null) : IRule
    {
        public RuleState? StartingState { get; } = Processor.GetRuleState(minValue, valueRange, 0, bag, bag, outsideStonesAllowed);

        public RuleProcessor GetProcessor()
        {
            return new Processor(bag, outsideStonesAllowed, minValue, valueRange);
        }

        private class Processor(PlayingBag bag, uint outsideStonesAllowed, uint minValue, uint? valueRange)
            : RuleProcessor(
                GetRuleState(minValue, valueRange, 0, bag, bag, outsideStonesAllowed)
                ?? throw new ArgumentException(Scrabble.Resources.Messages.BagCannotReachValue))
        {
            internal static RuleState? GetRuleState(uint minValue, uint? valueRange, uint currentValue, PlayingBag bag, PlayingBag additionalBag, uint outsideStonesAllowed)
            {
                outsideStonesAllowed = Math.Min(outsideStonesAllowed, bag.FullBag.TotalStones - bag.TotalStones);

                SortedDictionary<uint, uint> stoneCountByValueWithMaxOutsideStones = new(bag.StoneCountByValue);
                uint maxAdditionalBagValue = 0;
                if (outsideStonesAllowed > 0)
                {
                    uint toAdd = outsideStonesAllowed;
                    uint difference;
                    foreach (var entry in bag.FullBag.Letters.OrderByDescending(l => l.Value.Value))
                    {
                        difference = Math.Min(entry.Value.Count - additionalBag.GetStoneCount(entry.Key), toAdd);
                        if (difference > 0)
                        {
                            stoneCountByValueWithMaxOutsideStones[entry.Value.Value] += difference;
                            toAdd -= difference;
                            maxAdditionalBagValue += entry.Value.Value * difference;

                            if (toAdd == 0)
                            {
                                break;
                            }
                        }
                    }

                    difference = Math.Min(bag.FullBag.Jokers - additionalBag.GetStoneCount(null), toAdd);
                    if (difference > 0)
                    {
                        stoneCountByValueWithMaxOutsideStones[0] += difference;
                        toAdd -= difference;
                    }
                }

                uint maxValue = valueRange == null ? uint.MaxValue : minValue + valueRange.Value;
                if (currentValue > maxValue || currentValue + bag.TotalValue + maxAdditionalBagValue < minValue)
                {
                    return null;
                }

                if (currentValue + bag.TotalValue + maxAdditionalBagValue == minValue)
                {
                    return new(bag.TotalStones + outsideStonesAllowed, 0);
                }

                uint goingValue;
                uint minChars = 0;
                if (currentValue < minValue)
                {
                    goingValue = currentValue;
                    foreach (var kvp in stoneCountByValueWithMaxOutsideStones.Reverse())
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

                SortedDictionary<uint, uint> stoneCountByValueWithMinOutsideStones = new(bag.StoneCountByValue);
                uint minAdditionalBagValue = 0;
                if (outsideStonesAllowed > 0)
                {
                    uint toAdd = outsideStonesAllowed;

                    uint difference = Math.Min(bag.FullBag.Jokers - additionalBag.GetStoneCount(null), toAdd);
                    if (difference > 0)
                    {
                        stoneCountByValueWithMinOutsideStones[0] += difference;
                        toAdd -= difference;
                    }

                    if (toAdd > 0)
                    {
                        foreach (var entry in bag.FullBag.Letters.OrderBy(l => l.Value.Value))
                        {
                            difference = Math.Min(entry.Value.Count - additionalBag.GetStoneCount(entry.Key), toAdd);
                            if (difference > 0)
                            {
                                stoneCountByValueWithMinOutsideStones[entry.Value.Value] += difference;
                                toAdd -= difference;
                                minAdditionalBagValue += entry.Value.Value * difference;

                                if (toAdd == 0)
                                {
                                    break;
                                }
                            }
                        }
                    }
                }

                uint maxChars;

                if (currentValue + bag.TotalValue + minAdditionalBagValue <= maxValue)
                {
                    maxChars = bag.TotalStones + outsideStonesAllowed;
                }
                else
                {
                    maxChars = 0;
                    goingValue = currentValue;
                    foreach (var kvp in stoneCountByValueWithMinOutsideStones)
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

            private readonly Stack<(char? Stone, bool Outside)> history = [];
            private readonly PlayingBag ownBag = new(bag);
            private readonly PlayingBag additionalBag = new(bag);

            private uint outsideStonesUsed = 0;
            private uint usedValue = 0;

            protected override RuleState? AddChar(char c)
            {
                RuleState? state;

                bool outside;
                bool joker;
                if (ownBag.GetStoneCount(c) == 0)
                {
                    if (ownBag.GetStoneCount(null) == 0)
                    {
                        if (outsideStonesUsed < outsideStonesAllowed)
                        {
                            if (ownBag.FullBag.Letters.TryGetValue(c, out LetterDefinition? letterDef) && letterDef.Count > additionalBag.GetStoneCount(c))
                            {
                                additionalBag.InsertStone(c);
                                outsideStonesUsed++;
                                outside = true;
                                joker = false;
                            }
                            else
                            {
                                if (ownBag.FullBag.Jokers > additionalBag.GetStoneCount(null))
                                {
                                    additionalBag.InsertStone(null);
                                    outsideStonesUsed++;
                                    outside = true;
                                    joker = true;
                                }
                                else
                                {
                                    return null;
                                }
                            }
                        }
                        else
                        {
                            return null;
                        }
                    }
                    else
                    {
                        ownBag.ExtractStone(null);
                        outside = false;
                        joker = true;
                    }
                }
                else
                {
                    ownBag.ExtractStone(c);
                    outside = false;
                    joker = false;
                }

                if (!joker)
                {
                    usedValue += bag.FullBag.Letters[c].Value;
                }

                state = GetRuleState(minValue, valueRange, usedValue, ownBag, additionalBag, outsideStonesAllowed - outsideStonesUsed);

                if (state == null)
                {
                    if (outside)
                    {
                        outsideStonesUsed--;
                        additionalBag.ExtractStone(joker ? null : c);
                    }
                    else
                    {
                        if (joker)
                        {
                            ownBag.InsertStone(null);
                        }
                        else
                        {
                            ownBag.InsertStone(c);
                        }
                    }
                    if (!joker)
                    {
                        usedValue -= bag.FullBag.Letters[c].Value;
                    }
                }
                else
                {
                    history.Push((joker ? null : c, outside));
                }
                return state;
            }

            protected override void Undo()
            {
                var (Stone, Outside) = history.Pop();
                if (Outside)
                {
                    outsideStonesUsed--;
                    additionalBag.ExtractStone(Stone);
                }
                else
                {
                    ownBag.InsertStone(Stone);
                }

                if (Stone != null)
                {
                    usedValue -= bag.FullBag.Letters[(char)Stone].Value;
                }
            }
        }
    }
}
