namespace Dictionary.Rules.Impl
{
    public class NotRule(IRule rule) : IRule
    {
        public RuleState? StartingState => Processor.GetRuleState(rule.StartingState);

        public RuleProcessor GetProcessor()
        {
            return new Processor(rule);
        }

        private class Processor(IRule rule) : RuleProcessor(GetRuleState(rule.StartingState) ?? throw new ArgumentException(Resources.Messages.RuleAlwaysSatisfied, nameof(rule)))
        {
            internal static RuleState? GetRuleState(RuleState? innerState)
            {
                if (innerState?.MinChars == 0)
                {
                    return new(1);
                }
                else
                {
                    return new(0);
                }
            }

            readonly RuleProcessor innerProcessor = rule.GetProcessor();

            protected override RuleState? AddChar(char c)
            {
                if (innerProcessor.Length < Length)
                {
                    return new(0);
                }
                if (innerProcessor.TryPushChar(c))
                {
                    RuleState? newState = GetRuleState(innerProcessor.State);
                    if (newState is null)
                    {
                        innerProcessor.PopChar();
                        return null;
                    }
                    return newState;
                }
                return new(0);
            }

            protected override void Undo()
            {
                if (innerProcessor.Length == Length)
                {
                    innerProcessor.PopChar();
                }
            }            
        }
    }
}
