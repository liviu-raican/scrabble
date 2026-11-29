using System.Data;

namespace Dictionary.Rules.Impl
{
    public class SequenceRule(params IEnumerable<IRule> rules) : IRule
    {
        public RuleState? StartingState => Processor.GetRuleState([.. rules.Select(r => r.StartingState)]);

        public RuleProcessor GetProcessor()
        {
            return new Processor(rules);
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
                return new(MinChars: (uint)innerStates.Sum(s => s.MinChars), MaxRange: maxRange is null or >= uint.MaxValue ? null : (uint)maxRange);
            }

            private readonly IRule[] rules;
            private readonly RuleState[] startingStates;
            private readonly Dictionary<IRule, int> ruleIndexMap;
            private readonly Stack<List<RuleProcessor>> explorers;
            private readonly Dictionary<RuleProcessor, IRule> processorMap;

            public Processor(params IEnumerable<IRule> rules) : this(rules, [.. rules.Select(r => r.StartingState)])
            {
            }

            private Processor(IEnumerable<IRule> rules, RuleState?[] startingStates) : base(GetRuleState(startingStates) ?? throw new ArgumentException(Resources.Messages.NotAllRulesSatisfiable, nameof(rules)))
            {
                this.rules = [.. rules];
                this.startingStates = [.. startingStates.Select(s => s!)];

                ruleIndexMap = rules.Select((r, i) => new KeyValuePair<IRule, int>(r, i)).ToDictionary(p => p.Key, p => p.Value);
                processorMap = [];

                explorers = [];
                List<RuleProcessor> firstProcessors = [];
                List<int> startingIndices = GetNewProcessorIndicesFromIndex();

                foreach (int index in startingIndices)
                {
                    RuleProcessor processor = this.rules[index].GetProcessor();
                    firstProcessors.Add(processor);
                    processorMap.Add(processor, this.rules[index]);
                }
                explorers.Push(firstProcessors);
            }

            protected override RuleState? AddChar(char c)
            {
                List<RuleProcessor> newExplorers = [];
                HashSet<int> newProcessorIndices = [];
                uint minChars = uint.MaxValue;
                uint maxChars = 0;
                bool pushed = false;
                foreach (RuleProcessor explorer in explorers.Peek())
                {
                    if (explorer.TryPushChar(c))
                    {
                        int index = ruleIndexMap[processorMap[explorer]] + 1;
                        if (explorer.State.Satisfied)
                        {   
                            if (index < rules.Length)
                            {
                                foreach (int newIndex in GetNewProcessorIndicesFromIndex(index))
                                {
                                    newProcessorIndices.Add(newIndex);
                                }
                            }
                        }

                        RuleState stateOfRemainingRules = GetNonNullRuleState(startingStates.Skip(index).Prepend(explorer.State));
                        minChars = uint.Min(minChars, stateOfRemainingRules.MinChars);
                        maxChars = uint.Max(maxChars, stateOfRemainingRules.MaxChars);
                        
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

                foreach (int newIndex in newProcessorIndices)
                {
                    RuleProcessor newProcessor = rules[newIndex].GetProcessor();
                    newExplorers.Add(newProcessor);
                    processorMap.Add(newProcessor, rules[newIndex]);

                    RuleState stateOfRemainingRules = GetNonNullRuleState(startingStates.Skip(newIndex));
                    minChars = uint.Min(minChars, stateOfRemainingRules.MinChars);
                    maxChars = uint.Max(maxChars, stateOfRemainingRules.MaxChars);
                }

                explorers.Push(newExplorers);
                if (newExplorers.Count > 0)
                {
                    return new(minChars, maxChars - minChars);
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

            private List<int> GetNewProcessorIndicesFromIndex(int index = 0)
            {
                List<int> newIndices = [];

                while (index < rules.Length)
                {
                    if (startingStates[index].CanContinue)
                    {
                        newIndices.Add(index);

                        if (!startingStates[index].Satisfied)
                        {
                            break;
                        }
                    }

                    index++;
                }

                return newIndices;
            }
        }
    }
}
