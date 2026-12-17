namespace Dictionary.Rules.Impl
{
    public class SequenceRule(params IEnumerable<IRule> rules) : IRule
    {
        // Computed once per rule and shared by all its processors: the slot rules create nested processors very often.
        private readonly Lazy<Plan> plan = new(() => new Plan([.. rules]));

        public RuleState? StartingState => plan.Value.StartingState;

        public RuleProcessor GetProcessor()
        {
            return new Processor(plan.Value);
        }

        private sealed class Plan
        {
            internal IRule[] Rules { get; }
            internal RuleState?[] StartingStates { get; }
            internal RuleState? StartingState { get; }
            internal uint[] SuffixMinChars { get; } = [];
            internal ulong?[] SuffixMaxRange { get; } = [];
            internal int[][] NewIndexRuns { get; } = [];

            internal Plan(IRule[] rules)
            {
                Rules = rules;
                StartingStates = [.. rules.Select(r => r.StartingState)];
                StartingState = Processor.GetRuleState(StartingStates);
                if (StartingState is null)
                {
                    return;
                }

                SuffixMinChars = new uint[rules.Length + 1];
                SuffixMaxRange = new ulong?[rules.Length + 1];
                SuffixMaxRange[rules.Length] = 0;
                for (int i = rules.Length - 1; i >= 0; i--)
                {
                    SuffixMinChars[i] = SuffixMinChars[i + 1] + StartingStates[i]!.MinChars;
                    SuffixMaxRange[i] = SuffixMaxRange[i + 1] is null || StartingStates[i]!.MaxRange is null ? null : SuffixMaxRange[i + 1] + StartingStates[i]!.MaxRange!.Value;
                }
                NewIndexRuns = [.. Enumerable.Range(0, rules.Length + 1).Select(GetNewProcessorIndicesFromIndex)];
            }

            private int[] GetNewProcessorIndicesFromIndex(int index)
            {
                List<int> newIndices = [];

                while (index < Rules.Length)
                {
                    if (StartingStates[index]!.CanContinue)
                    {
                        newIndices.Add(index);

                        if (!StartingStates[index]!.Satisfied)
                        {
                            break;
                        }
                    }

                    index++;
                }

                return [.. newIndices];
            }
        }

        private class Processor : RuleProcessor
        {
            internal static RuleState? GetRuleState(IEnumerable<RuleState?> innerStates)
            {
                if (innerStates.Any(s => s == null))
                {
                    return null;
                }

                return GetNonNullRuleState(innerStates.Select(s => s!));
            }

            private static RuleState GetNonNullRuleState(IEnumerable<RuleState> innerStates)
            {
                // A null range is unbounded, and so is a sum of ranges that no longer fits in a uint.
                ulong? maxRange = innerStates.Aggregate((ulong?)0, (sum, s) => sum is null || s.MaxRange is null ? null : sum + s.MaxRange.Value);
                return new(MinChars: (uint)innerStates.Sum(s => s.MinChars), MaxRange: maxRange is null or uint.MaxValue ? null : (uint)maxRange);
            }

            private readonly IRule[] rules;
            private readonly Stack<List<RuleProcessor>> explorers;
            private readonly Dictionary<RuleProcessor, int> processorMap;
            private readonly uint[] suffixMinChars;
            private readonly ulong?[] suffixMaxRange;
            private readonly int[][] newIndexRuns;

            // Same result as GetNonNullRuleState over the given state followed by the starting states from index on.
            private (uint MinChars, uint MaxChars) RemainingBounds(RuleState? first, int index)
            {
                ulong? maxRange = suffixMaxRange[index];
                uint minChars = suffixMinChars[index];
                if (first is not null)
                {
                    minChars += first.MinChars;
                    maxRange = maxRange is null || first.MaxRange is null ? null : maxRange + first.MaxRange.Value;
                }
                return (minChars, maxRange is null || maxRange >= uint.MaxValue ? uint.MaxValue : minChars + (uint)maxRange);
            }

            internal Processor(Plan plan) : base(plan.StartingState ?? throw new ArgumentException(Resources.Messages.NotAllRulesSatisfiable, "rules"))
            {
                rules = plan.Rules;
                suffixMinChars = plan.SuffixMinChars;
                suffixMaxRange = plan.SuffixMaxRange;
                newIndexRuns = plan.NewIndexRuns;

                processorMap = [];

                explorers = [];
                List<RuleProcessor> firstProcessors = [];
                foreach (int index in newIndexRuns[0])
                {
                    RuleProcessor processor = rules[index].GetProcessor();
                    firstProcessors.Add(processor);
                    processorMap.Add(processor, index);
                }
                explorers.Push(firstProcessors);
            }

            protected override RuleState? AddChar(char c)
            {
                List<RuleProcessor> newExplorers = [];
                ulong newProcessorIndices = 0;
                uint minChars = uint.MaxValue;
                uint maxChars = 0;
                bool pushed = false;
                foreach (RuleProcessor explorer in explorers.Peek())
                {
                    if (explorer.TryPushChar(c))
                    {
                        int index = processorMap[explorer] + 1;
                        if (explorer.State.Satisfied)
                        {
                            foreach (int newIndex in newIndexRuns[index])
                            {
                                newProcessorIndices |= 1UL << newIndex;
                            }
                        }

                        var (remainingMin, remainingMax) = RemainingBounds(explorer.State, index);
                        minChars = uint.Min(minChars, remainingMin);
                        maxChars = uint.Max(maxChars, remainingMax);

                        if (explorer.State.CanContinue)
                        {
                            newExplorers.Add(explorer);
                        }
                        else
                        {
                            explorer.PopChar();
                        }

                        pushed = true;
                    }
                }

                if (!pushed)
                {
                    return null;
                }

                for (int newIndex = 0; newProcessorIndices != 0; newIndex++, newProcessorIndices >>= 1)
                {
                    if ((newProcessorIndices & 1) == 0)
                    {
                        continue;
                    }

                    RuleProcessor newProcessor = rules[newIndex].GetProcessor();
                    newExplorers.Add(newProcessor);
                    processorMap.Add(newProcessor, newIndex);

                    var (remainingMin, remainingMax) = RemainingBounds(null, newIndex);
                    minChars = uint.Min(minChars, remainingMin);
                    maxChars = uint.Max(maxChars, remainingMax);
                }

                explorers.Push(newExplorers);
                if (newExplorers.Count > 0)
                {
                    return new(minChars, maxChars == uint.MaxValue ? null : maxChars - minChars);
                }
                else
                {
                    return new(0, 0);
                }
            }

            protected override void Undo()
            {
                foreach (var processor in explorers.Pop())
                {
                    if (processor.Length > 0)
                    {
                        processor.PopChar();
                    }
                    else
                    {
                        processorMap.Remove(processor);
                    }
                }
            }
        }
    }
}
