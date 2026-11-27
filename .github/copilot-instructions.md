# Copilot Instructions

## Project Guidelines
- For WordFinder pattern syntax, use # for WordRule, & for the infix AllRule, derive numeric letter sets from PlayingBag.FullBag definitions, and normalize patterns to uppercase.
- WordFinder pattern precedence follows regular expressions: implicit concatenation (sequence) binds tightest, then &, then | (lowest). Same-operator chains flatten into a single SequenceRule, AllRule or AnyRule with all operands; parentheses override precedence.