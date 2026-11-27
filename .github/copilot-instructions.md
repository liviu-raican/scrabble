# Copilot Instructions

## Project Guidelines
- For WordFinder pattern syntax, use # for WordRule, & for the infix AllRule, derive numeric letter sets from PlayingBag.FullBag definitions, and normalize patterns to uppercase.
- WordFinder pattern precedence: & binds more tightly than |. Same-operator chains flatten into a single AllRule or AnyRule with all operands; implicit concatenation remains outside those operator expressions and parentheses override precedence.