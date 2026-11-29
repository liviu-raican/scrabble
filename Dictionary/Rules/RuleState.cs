namespace Dictionary.Rules
{
    public record RuleState(uint MinChars, uint? MaxRange = null)
    {
        public bool CanContinue => !Satisfied || MaxRange > 0;
        public bool Satisfied => MinChars == 0;
        public uint MaxChars => MaxRange == null ? uint.MaxValue : MinChars + MaxRange.Value;
    }
}
