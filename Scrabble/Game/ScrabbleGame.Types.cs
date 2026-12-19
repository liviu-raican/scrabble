using Dictionary.Rules;
using Scrabble.Definition;
using System.Text.RegularExpressions;

namespace Scrabble.Game
{
    partial class ScrabbleGame
	{
		private record Adjacent(HashSet<char> AllowedLetters, uint AddedValue);

		private interface IScoreSquare
		{
			uint LetterFactor { get; }
			uint WordFactor { get; }
			uint Added { get; }
        }

		private record SquareScore(uint WordFactor, Multiplier? Multiplier, uint? CrossValue);

		private record WordSlot(IRule WordRule, SquareScore[] Squares)
		{
			internal bool[] Field { get; } = [.. Squares.Select(sq => sq.Multiplier is null)];
		}

		private record Atom
		{
			private readonly bool isCenter;

			internal bool FreeBefore { get; init; }
			internal bool FreeAfter { get; init; }
			internal bool Free { get; init; }
			internal Adjacent? Adjacent { get; init; }
			internal bool IsConnected => !FreeBefore || !FreeAfter || !Free || Adjacent != null || isCenter;

			internal Atom(bool freeBefore, bool freeAfter, bool free = true)
			{
				FreeBefore = freeBefore;
				FreeAfter = freeAfter;
				Free = free;
			}

			internal Atom(bool freeBefore, bool freeAfter, Adjacent adjacent) : this(freeBefore, freeAfter)
			{
				Adjacent = adjacent;
			}

			internal Atom() : this(true, true)
			{
				isCenter = true;
			}
		}

		private record Coords(uint Row, uint Column);

		private record Range(uint From, uint Span)
		{
			internal uint To { get; } = From + Span;
        }

		private class MandatoryJokers(uint jokers, uint inWord)
		{
			internal uint Jokers { get; set; } = jokers;
			internal uint InWord { get; set; } = inWord;
		}

        [GeneratedRegex(@"\([^)]+\)|.")]
        private static partial Regex PlayedWordRegex();
    }
}
