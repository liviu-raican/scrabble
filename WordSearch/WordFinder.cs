using Dictionary;
using Dictionary.Rules;
using Dictionary.Rules.Impl;
using Scrabble.Game;
using System.Globalization;
using Scrabble.Rule;
using WordSearch.Resources;
using static Scrabble.Game.PlayedWord;

namespace WordSearch;

public sealed class WordFinder(DawgxDictionary dictionary)
{
    /// <summary>
    /// Letters the '/' token treats as vowels, across the supported languages: A E I O U and Y, plus their accented
    /// forms (Romanian Ă Â Î, French, Spanish, Italian, German umlauts) and the ligatures Æ Œ. Every other letter of the
    /// bag counts as a consonant for '\'.
    /// </summary>
    public const string Vowels = "AEIOUYÀÁÂÃÄÅÆÈÉÊËÌÍÎÏÒÓÔÕÖØÙÚÛÜÝŸĂŒ";

    private readonly DawgxDictionary dictionary = dictionary ?? throw new ArgumentNullException(nameof(dictionary));

    public IEnumerable<ScoredWord> FindWords(string pattern, PlayingBag playingBag, uint minValue = 0, uint? maxValueRange = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(playingBag);

        return dictionary.FindWords(CreateRule(pattern, playingBag, minValue, maxValueRange), cancellationToken)
            .Select(word =>
            {
                // Work out the jokers on a copy: the search itself reads playingBag, so it must not be consumed.
                PlayingBag remaining = new(playingBag);
                BoardStone[] stones = [.. word.Select(
                    letter => new BoardStone(letter, !remaining.ExtractStone(letter) && remaining.ExtractStone(null))
                    )];
                return new ScoredWord(stones, (uint)stones.Sum(stone => stone.Joker ? 0 : playingBag.FullBag.Letters[stone.Letter].Value));
            });
    }

    private AllRule CreateRule(string pattern, PlayingBag playingBag, uint minValue, uint? maxValueRange)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(playingBag);

        IRule patternRule = new PatternParser(pattern, playingBag, dictionary).Parse();

        return new AllRule([patternRule, new ValueRule(playingBag, minValue, maxValueRange)]);
    }

    private sealed class PatternParser(string pattern, PlayingBag playingBag, DawgxDictionary dictionary)
    {
        private readonly string pattern = pattern.ToUpperInvariant();
        private int position;

        public IRule Parse()
        {
            IRule rule = ParseExpression();
            if (position != pattern.Length)
            {
                throw Error(Messages.UnexpectedCharacter, pattern[position]);
            }

            return rule;
        }

        private IRule ParseAny()
        {
            List<IRule> rules = [ParseAll()];
            while (Take('|'))
            {
                rules.Add(ParseAll());
            }

            return rules.Count == 1 ? rules[0] : new AnyRule(rules);
        }

        private IRule ParseAll()
        {
            List<IRule> rules = [ParseSequence()];
            while (Take('&'))
            {
                rules.Add(ParseSequence());
            }

            return rules.Count == 1 ? rules[0] : new AllRule(rules);
        }

        // Precedence, tightest first: sequence, then '&', then '|' (as in regular expressions).
        private IRule ParseExpression() => ParseAny();

        private IRule ParseSequence()
        {
            List<IRule> sequence = [];
            while (position < pattern.Length && !IsExpressionEnd(pattern[position]))
            {
                sequence.Add(ParsePrimary());
            }

            if (sequence.Count == 0)
            {
                throw Error(Messages.ExpectedRule);
            }

            return sequence.Count == 1 ? sequence[0] : new SequenceRule(sequence);
        }

        private IRule ParsePrimary()
        {
            char current = pattern[position];
            if (current == '(')
            {
                position++;
                IRule rule = ParseExpression();
                Require(')');
                return rule;
            }

            if (current == '[')
            {
                position++;
                IRule rule = new OptionalRule(ParseExpression());
                Require(']');
                return rule;
            }

            if (current == '{')
            {
                return ParseLengthRule();
            }

            if (char.IsLetter(current))
            {
                int start = position++;
                while (position < pattern.Length && char.IsLetter(pattern[position]))
                {
                    position++;
                }

                return new StringRule(pattern[start..position]);
            }

            if (char.IsDigit(current))
            {
                position++;
                int value = current == '0' ? 10 : current - '0';
                bool atLeast = Take('+');
                bool atMost = !atLeast && Take('-');

                IEnumerable<char> letters = playingBag.FullBag.Letters
                    .Where(entry => atLeast ? entry.Value.Value >= value : atMost ? entry.Value.Value <= value : entry.Value.Value == value)
                    .Select(entry => char.ToUpperInvariant(entry.Key));

                return new SetRule([.. letters]);
            }

            position++;
            return current switch
            {
                '*' => new WildcardRule(),
                '?' => new CharRule(),
                '/' => new SetRule([.. Vowels]),
                '\\' => new SetRule([.. playingBag.FullBag.Letters.Keys
                    .Select(char.ToUpperInvariant)
                    .Where(letter => !Vowels.Contains(letter))]),
                '#' => new WordRule(dictionary),
                _ => throw Error(Messages.UnexpectedCharacter, current)
            };
        }

        private LengthRule ParseLengthRule()
        {
            position++;
            uint? minimum = ParseLengthValue();

            if (Take('-'))
            {
                uint? maximum = ParseLengthValue();
                Require('}');

                if (minimum is null && maximum is null)
                {
                    throw Error(Messages.LengthRuleNeedsLimit);
                }

                if (minimum is not null && maximum is not null && minimum > maximum)
                {
                    throw Error(Messages.LengthRuleMinAboveMax);
                }

                uint minLength = minimum ?? 0;
                uint? range = maximum is null ? null : maximum.Value - minLength;
                return new LengthRule(minLength, range);
            }

            if (minimum is null)
            {
                throw Error(Messages.LengthRuleNeedsNumber);
            }

            Require('}');
            return new LengthRule(minimum.Value);
        }

        private uint? ParseLengthValue()
        {
            int start = position;
            while (position < pattern.Length && char.IsDigit(pattern[position]))
            {
                position++;
            }

            if (start == position)
            {
                return null;
            }

            if (!uint.TryParse(pattern[start..position], out uint value))
            {
                throw Error(Messages.LengthRuleValueTooLarge);
            }

            return value;
        }

        private bool Take(char expected)
        {
            if (position < pattern.Length && pattern[position] == expected)
            {
                position++;
                return true;
            }

            return false;
        }

        private void Require(char expected)
        {
            if (!Take(expected))
            {
                throw Error(Messages.ExpectedCharacter, expected);
            }
        }

        private static bool IsExpressionEnd(char current) => current is ')' or ']' or '|' or '&';

        private FormatException Error(string message, params object[] args) =>
            new(string.Format(CultureInfo.CurrentCulture, Messages.InvalidPattern, position, string.Format(CultureInfo.CurrentCulture, message, args)));
    }

    public sealed record ScoredWord(BoardStone[] Stones, uint Value)
    {
        override public string ToString() => string.Concat(Stones.Select(stone => stone.Joker ? $"({stone.Letter})" : stone.Letter.ToString()));
    }
}
