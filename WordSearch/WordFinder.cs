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

        return new AllRule([patternRule, new ValueRule(playingBag, 0, minValue, maxValueRange)]);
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

        private IRule ParseAny(IRule? seed)
        {
            List<IRule> rules = [ParseAll(seed)];
            while (Take('|'))
            {
                rules.Add(ParseAll(null));
            }

            return rules.Count == 1 ? rules[0] : new AnyRule(rules);
        }

        private IRule ParseAll(IRule? seed)
        {
            List<IRule> rules = [ParseSequence(seed)];
            while (Take('&'))
            {
                rules.Add(ParseSequence(null));
            }

            return rules.Count == 1 ? rules[0] : new AllRule(rules);
        }

        // Precedence, tightest first: sequence, then '&', then '|' (as in regular expressions). A mini-bag '@{...}' binds
        // loosest: it applies to everything on its left up to the enclosing bracket (or the start of the pattern), and
        // whatever follows it continues as if that bagged part were the first item of a new sequence.
        private IRule ParseExpression()
        {
            IRule? seed = null;
            while (true)
            {
                IRule rule = ParseAny(seed);
                if (!Take('@'))
                {
                    return rule;
                }

                seed = ParseMiniBag(rule);
                if (position == pattern.Length || pattern[position] is ')' or ']')
                {
                    return seed;
                }
            }
        }

        /// <param name="seed">An already parsed rule that starts the sequence (the part a mini-bag applied to), if any.</param>
        private IRule ParseSequence(IRule? seed)
        {
            List<IRule> sequence = seed is null ? [] : [seed];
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
            if (position == pattern.Length || IsExpressionEnd(pattern[position]))
            {
                throw Error(Messages.ExpectedRule);
            }

            char current = pattern[position];
            if (current == '!')
            {
                // Negates the (...) group right after it; the brackets are required, so what is negated is never ambiguous.
                position++;
                if (position == pattern.Length || pattern[position] != '(')
                {
                    throw Error(Messages.NotNeedsGroup);
                }

                return new NotRule(ParsePrimary());
            }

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
                // {n}, {n-m}, {n-}, {-m} and {} are length rules; {letters} and {letters#letters} are letter groups.
                char next = position + 1 < pattern.Length ? pattern[position + 1] : '}';
                return char.IsDigit(next) || next is '-' or '}' ? ParseLengthRule() : ParseLetterGroup();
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

        /// <summary>
        /// <c>{ABC}</c>: a group that holds all of these letters, in any order (<see cref="MandatoryLettersRule"/>).
        /// <c>{CA#A}</c>: one letter that, put in place of '#', makes a dictionary word (<see cref="CrosswordRule"/>).
        /// </summary>
        private IRule ParseLetterGroup()
        {
            int open = position++;
            int start = position;
            while (position < pattern.Length && pattern[position] != '}')
            {
                char c = pattern[position];
                if (!char.IsLetter(c) && c != '#')
                {
                    throw Error(Messages.LetterGroupInvalidCharacter, c);
                }

                position++;
            }

            string content = pattern[start..position];
            Require('}');

            int hash = content.IndexOf('#');
            if (hash < 0)
            {
                return new MandatoryLettersRule(content);
            }

            if (content.IndexOf('#', hash + 1) >= 0)
            {
                position = open;
                throw Error(Messages.CrosswordNeedsOneHash);
            }

            CrosswordRule rule = new(content[..hash], content[(hash + 1)..], dictionary);
            try
            {
                // Fails now, with the position, when no dictionary word starts with the prefix.
                rule.GetProcessor();
            }
            catch (ArgumentException ex)
            {
                position = open;
                throw Error(ex.Message);
            }

            return rule;
        }

        /// <summary>
        /// The <c>{...}</c> after '@': letters and '?' (one more stone from the rest of the full letter bag, outside this mini-bag), each optionally followed by a count, e.g. <c>{A3B?}</c>.
        /// The stones must exist in the full letter bag; <paramref name="rule"/> may then only use these stones.
        /// </summary>
        private AllRule ParseMiniBag(IRule rule)
        {
            int at = position - 1;
            Require('{');

            List<char?> stones = [];
            uint allowedOutsideStones = 0;
            while (position < pattern.Length && pattern[position] != '}')
            {
                char c = pattern[position];
                if (char.IsDigit(c))
                {
                    throw Error(Messages.MiniBagStartsWithNumber);
                }

                if (!char.IsLetter(c) && c != '?')
                {
                    throw Error(Messages.MiniBagInvalidCharacter, c);
                }

                position++;
                int countStart = position;
                while (position < pattern.Length && char.IsDigit(pattern[position]))
                {
                    position++;
                }

                int count = 1;
                if (countStart < position && (!int.TryParse(pattern[countStart..position], out count) || count > MaxMiniBagCount))
                {
                    count = MaxMiniBagCount; // More than any bag holds, so the PlayingBag constructor rejects it below.
                }

                if (c == '?')
                {
                    allowedOutsideStones += (uint)count;
                }
                else
                {
                    stones.AddRange(Enumerable.Repeat((char?)c, count));
                }
            }

            Require('}');

            PlayingBag miniBag;
            try
            {
                miniBag = new PlayingBag(playingBag.FullBag, stones);
            }
            catch (Exception ex)
            {
                position = at;
                throw Error(ex.Message);
            }

            return new AllRule(rule, new ValueRule(miniBag, allowedOutsideStones));
        }

        private const int MaxMiniBagCount = 1000;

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

        private static bool IsExpressionEnd(char current) => current is ')' or ']' or '|' or '&' or '@';

        private FormatException Error(string message, params object[] args) =>
            new(string.Format(CultureInfo.CurrentCulture, Messages.InvalidPattern, position, string.Format(CultureInfo.CurrentCulture, message, args)));
    }

    public sealed record ScoredWord(BoardStone[] Stones, uint Value)
    {
        override public string ToString() => string.Concat(Stones.Select(stone => stone.Joker ? $"({stone.Letter})" : stone.Letter.ToString()));
    }
}
