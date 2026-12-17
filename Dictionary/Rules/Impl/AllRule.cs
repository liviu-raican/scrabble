namespace Dictionary.Rules.Impl
{
    public class AllRule(params IEnumerable<IRule> rules) : IRule
    {
        public RuleState? StartingState => Processor.GetRuleState([.. rules.Select(r => r.StartingState)]);

        public RuleProcessor GetProcessor()
        {
            return new Processor(rules);
        }

        private class Processor(params IEnumerable<IRule> rules) : RuleProcessor(GetRuleState([.. rules.Select(r => r.StartingState)]) ?? throw new ArgumentException(Resources.Messages.NotAllRulesSatisfiable, nameof(rules)))
        {
            internal static RuleState? GetRuleState(IEnumerable<RuleState?> innerStates)
            {
                uint minChars = 0;
                uint maxChars = uint.MaxValue;
                foreach (RuleState? state in innerStates)
                {
                    if (state is null)
                    {
                        return null;
                    }

                    minChars = uint.Max(minChars, state.MinChars);
                    maxChars = uint.Min(maxChars, state.MaxChars);
                }

                return minChars <= maxChars ? new(MinChars: minChars, MaxRange: maxChars - minChars) : null;
            }

            private readonly RuleProcessor[] processors = [.. rules.Select(r => r.GetProcessor())];

            protected override RuleState? AddChar(char c)
            {
                int pushed = 0;
                while (pushed < processors.Length && processors[pushed].TryPushChar(c))
                {
                    pushed++;
                }

                RuleState? nextState;
                if (pushed == processors.Length && (nextState = GetRuleState(processors.Select(p => p.State))) != null)
                {
                    return nextState;
                }

                for (int i = 0; i < pushed; i++)
                {
                    processors[i].PopChar();
                }
                return null;
            }

            protected override void Undo()
            {
                foreach (var processor in processors)
                {
                    processor.PopChar();
                }
            }
        }
    }
}
