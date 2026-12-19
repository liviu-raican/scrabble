using Dictionary;
using Dictionary.Rules;
using Dictionary.Rules.Impl;
using Scrabble.Definition;
using Scrabble.Rule;
using System.Collections.Concurrent;
using System.Reflection.Metadata.Ecma335;
using System.Text;
using static Scrabble.Game.PlayedWord;

namespace Scrabble.Game
{
    public partial class ScrabbleGame
    {
        private readonly Coords center;
        private readonly PlayingBag playingBag;
        private readonly BoardStone?[,] stones;
        private readonly Atom[,] horizontalAtoms;
        private readonly Atom[,] verticalAtoms;
        private readonly WordSlot?[,] horizontalSlots;
        private readonly WordSlot?[,] verticalSlots;
        private readonly Stack<PlayedWord> playedWords;

        public Board Board { get; }
        public LetterBag Bag { get; }
        public DawgxDictionary Dictionary { get; }
        public uint Score => (uint)playedWords.Sum(w => w.Score);
        public PlayedWord[] PlayedWords => [.. playedWords.Reverse()];
        public GameBoard GameBoard { get; }
        public PlayingBagView PlayingBagView { get; }
        public uint PlaysCount => (uint)playedWords.Count;

        public ScrabbleGame(Board board, LetterBag bag, DawgxDictionary dictionary)
        {
            Board = board;
            Bag = bag;            
            Dictionary = dictionary;

            playingBag = new(bag);
            PlayingBagView = new(playingBag);
            stones = new BoardStone[board.Rows, board.Columns];
            GameBoard = new(stones);

            center = new(board.Rows / 2, board.Columns / 2);

            horizontalAtoms = new Atom[board.Rows, board.Columns];
            verticalAtoms = new Atom[board.Rows, board.Columns];

            for (int i = 0; i < board.Rows; i++)
            {
                for (int j = 0; j < board.Columns; j++)
                {
                    horizontalAtoms[i, j] = new Atom(true, true);
                    verticalAtoms[j, i] = new Atom(true, true);
                }
            }

            horizontalSlots = new WordSlot?[board.Rows, board.Columns];
            verticalSlots = new WordSlot?[board.Rows, board.Columns];

            Dictionary<uint, Range> pendingHorizontalSlotUpdates = [];
            Dictionary<uint, Range> pendingVerticalSlotUpdates = [];

            TryReplaceAtom(true, center.Row, center.Column, new(), pendingHorizontalSlotUpdates);
            TryReplaceAtom(false, center.Row, center.Column, new(), pendingVerticalSlotUpdates);

            UpdatePendingSlots(true, pendingHorizontalSlotUpdates);
            UpdatePendingSlots(false, pendingVerticalSlotUpdates);

            playedWords = [];
        }

        public ScrabbleGame(ScrabbleGame original)
        {
            Board = original.Board;
            Bag = original.Bag;
            Dictionary = original.Dictionary;

            playingBag = new(original.playingBag);
            PlayingBagView = new(playingBag);

            stones = (BoardStone?[,])original.stones.Clone();
            GameBoard = new(stones);

            center = original.center;

            horizontalAtoms = (Atom[,])original.horizontalAtoms.Clone();
            verticalAtoms = (Atom[,])original.verticalAtoms.Clone();

            horizontalSlots = (WordSlot?[,])original.horizontalSlots.Clone();
            verticalSlots = (WordSlot?[,])original.verticalSlots.Clone();

            playedWords = new(original.playedWords.Reverse());
        }

        public PlayedWord PlayWord(bool horizontal, uint row, uint column, string word)
        {
            return PlayWord(horizontal, row, column,
                [.. PlayedWordRegex().Matches(word)
                    .Select(m =>
                    {
                        bool inParentheses = m.Value.StartsWith('(');
                        return new BoardStone(inParentheses ? m.Value[1] : m.Value[0], inParentheses);
                    })]
                    );
        }

        public PlayedWord PlayWord(bool horizontal, uint row, uint column, BoardStone[] word)
        {
            if (row >= Board.Rows || column >= Board.Columns)
            {
                throw new Exception(Resources.Messages.CoordinatesNotOnBoard);
            }

            WordSlot slot = (horizontal ? horizontalSlots : verticalSlots)[row, column] ?? throw new Exception(Resources.Messages.WordCannotBePlayedThere);

            if (slot.WordRule.StartingState == null)
            {
                throw new Exception(Resources.Messages.WordCannotBePlayedThere);
            }

            RuleProcessor processor = slot.WordRule.GetProcessor();
            List<char?> newStones = [];
            Coords start = new(row, column);

            for (int i = 0; i < word.Length; i++)
            {
                BoardStone stone = word[i];

                if (!processor.TryPushChar(stone.Letter))
                {
                    throw new Exception(Resources.Messages.WordCannotBePlayedThere);
                }

                Coords coords = GetNewCoords(horizontal, row, column, i)!;
                BoardStone? currentStone = stones[coords.Row, coords.Column];

                if (currentStone == null)
                {
                    newStones.Add(stone.Joker ? null : stone.Letter);
                }
                else
                {
                    if (stone.Joker)
                    {
                        throw new Exception(Resources.Messages.JokersOnlyOnEmptySquares);
                    }
                }
            }

            if (!playingBag.HasStones(newStones))
            {
                throw new Exception(Resources.Messages.NotEnoughLettersToPlay);
            }

            if (!Dictionary.WordExists(string.Concat(word.Select(s => s.Letter))))
            {
                throw new Exception(Resources.Messages.WordDoesNotExist);
            }

            // play is valid

            // calculate the score
            uint score = CalculateScore(slot, [.. word.Select(s => s.Joker ? null : (char?)s.Letter)], out _);

            // remove the stones from the bag
            foreach (char? letter in newStones)
            {
                playingBag.ExtractStone(letter);
            }

            // update the atoms and board
            Atom[,] atomLineChart = horizontal ? horizontalAtoms : verticalAtoms;
            Atom[,] atomCrossChart = horizontal ? verticalAtoms : horizontalAtoms;
            PlayedWordStone[] playedStones = new PlayedWordStone[word.Length];
            Dictionary<uint, Range> pendingHorizontalSlotUpdates = [];
            Dictionary<uint, Range> pendingVerticalSlotUpdates = [];
            for (int i = 0; i < word.Length; i++)
            {
                Coords coords = GetNewCoords(horizontal, row, column, i)!;
                BoardStone? currentStone = stones[coords.Row, coords.Column];

                playedStones[i] = new(word[i], currentStone == null);

                if (currentStone == null)
                {
                    // place stone inside word
                    stones[coords.Row, coords.Column] = word[i];

                    // update atoms in word
                    TryReplaceAtomHelper(horizontal, coords.Row, coords.Column, new(i == 0, i == word.Length - 1, false));
                    Atom currentCrossAtom = atomCrossChart[coords.Row, coords.Column];
                    TryReplaceAtomHelper(!horizontal, coords.Row, coords.Column, new(currentCrossAtom.FreeBefore, currentCrossAtom.FreeAfter, false));

                    // update atoms coming across to word
                    Coords? crossCoords = GetNewCoords(!horizontal, coords.Row, coords.Column, -1);
                    if (crossCoords != null)
                    {
                        Atom preCrossAtom = atomCrossChart[crossCoords.Row, crossCoords.Column];
                        Atom preLineAtom = atomLineChart[crossCoords.Row, crossCoords.Column];
                        if (preCrossAtom.Free)
                        {
                            TryReplaceAtomHelper(!horizontal, crossCoords.Row, crossCoords.Column, preCrossAtom.Adjacent == null ? new(preCrossAtom.FreeBefore, false) : new(preCrossAtom.FreeBefore, false, preCrossAtom.Adjacent));
                        }
                        else
                        {
                            TryReplaceAtomHelper(!horizontal, crossCoords.Row, crossCoords.Column, new(preCrossAtom.FreeBefore, false, false));
                            while (crossCoords != null && !(preLineAtom = atomLineChart[crossCoords.Row, crossCoords.Column]).Free)
                            {
                                crossCoords = GetNewCoords(!horizontal, crossCoords.Row, crossCoords.Column, -1);
                            }
                        }

                        if (crossCoords != null)
                        {
                            TryReplaceAtomHelper(horizontal, crossCoords.Row, crossCoords.Column, new(preLineAtom.FreeBefore, preLineAtom.FreeAfter, GetAdjacent(horizontal, crossCoords.Row, crossCoords.Column)!));
                        }
                    }

                    // update atoms going across from word
                    crossCoords = GetNewCoords(!horizontal, coords.Row, coords.Column, 1);
                    if (crossCoords != null)
                    {
                        Atom postCrossAtom = atomCrossChart[crossCoords.Row, crossCoords.Column];
                        Atom postLineAtom = atomLineChart[crossCoords.Row, crossCoords.Column];
                        if (postCrossAtom.Free)
                        {
                            TryReplaceAtomHelper(!horizontal, crossCoords.Row, crossCoords.Column, postCrossAtom.Adjacent == null ? new(false, postCrossAtom.FreeAfter) : new(false, postCrossAtom.FreeAfter, postCrossAtom.Adjacent));
                        }
                        else
                        {
                            TryReplaceAtomHelper(!horizontal, crossCoords.Row, crossCoords.Column, new(false, postCrossAtom.FreeAfter, false));
                            while (crossCoords != null && !(postLineAtom = atomLineChart[crossCoords.Row, crossCoords.Column]).Free)
                            {
                                crossCoords = GetNewCoords(!horizontal, crossCoords.Row, crossCoords.Column, 1);
                            }
                        }

                        if (crossCoords != null)
                        {
                            TryReplaceAtomHelper(horizontal, crossCoords.Row, crossCoords.Column, new(postLineAtom.FreeBefore, postLineAtom.FreeAfter, GetAdjacent(horizontal, crossCoords.Row, crossCoords.Column)!));
                        }
                    }
                }
                else
                {
                    // update atom in word
                    TryReplaceAtomHelper(horizontal, coords.Row, coords.Column, new(i == 0, i == word.Length - 1, false));
                }
            }

            // update atoms before word
            Coords? sideCoords = GetNewCoords(horizontal, row, column, -1);
            if (sideCoords != null)
            {
                Atom currentAtom = atomLineChart[sideCoords.Row, sideCoords.Column];
                Atom newAtom = currentAtom.Adjacent == null ? new(currentAtom.FreeBefore, false) : new(currentAtom.FreeBefore, false, currentAtom.Adjacent);
                TryReplaceAtomHelper(horizontal, sideCoords.Row, sideCoords.Column, newAtom);

                currentAtom = atomCrossChart[sideCoords.Row, sideCoords.Column];
                newAtom = new(currentAtom.FreeBefore, currentAtom.FreeAfter, GetAdjacent(!horizontal, sideCoords.Row, sideCoords.Column)!);
                TryReplaceAtomHelper(!horizontal, sideCoords.Row, sideCoords.Column, newAtom);
            }

            // update atoms after word
            sideCoords = GetNewCoords(horizontal, row, column, word.Length);
            if (sideCoords != null)
            {
                Atom currentAtom = atomLineChart[sideCoords.Row, sideCoords.Column];
                Atom newAtom = currentAtom.Adjacent == null ? new(false, currentAtom.FreeAfter) : new(false, currentAtom.FreeAfter, currentAtom.Adjacent);
                TryReplaceAtomHelper(horizontal, sideCoords.Row, sideCoords.Column, newAtom);

                currentAtom = atomCrossChart[sideCoords.Row, sideCoords.Column];
                newAtom = new(currentAtom.FreeBefore, currentAtom.FreeAfter, GetAdjacent(!horizontal, sideCoords.Row, sideCoords.Column)!);
                TryReplaceAtomHelper(!horizontal, sideCoords.Row, sideCoords.Column, newAtom);
            }

            // update slots
            UpdatePendingSlots(true, pendingHorizontalSlotUpdates);
            UpdatePendingSlots(false, pendingVerticalSlotUpdates);

            // Add the played word to the list
            PlayedWord playedWord = new(horizontal, row, column, playedStones, score);
            playedWords.Push(playedWord);

            return playedWord;

            void TryReplaceAtomHelper(bool horizontal, uint row, uint column, Atom newAtom)
            {
                TryReplaceAtom(horizontal, row, column, newAtom, horizontal ? pendingHorizontalSlotUpdates : pendingVerticalSlotUpdates);
            }
        }

        public bool Undo()
        {
            if (playedWords.Count == 0)
            {
                return false;
            }

            // remove the played word from the list
            PlayedWord word = playedWords.Pop();

            // remove the stones from the board
            for (int i = 0; i < word.Stones.Length; i++)
            {
                if (word.Stones[i].Played)
                {
                    Coords coords = GetNewCoords(word.Horizontal, word.Row, word.Column, i)!;
                    stones[coords.Row, coords.Column] = null;
                }
            }

            // update the atoms and board
            Atom[,] atomLineChart = word.Horizontal ? horizontalAtoms : verticalAtoms;
            Atom[,] atomCrossChart = word.Horizontal ? verticalAtoms : horizontalAtoms;
            Dictionary<uint, Range> pendingHorizontalSlotUpdates = [];
            Dictionary<uint, Range> pendingVerticalSlotUpdates = [];
            for (int i = 0; i < word.Stones.Length; i++)
            {
                PlayedWordStone playedStone = word.Stones[i];
                Coords coords = GetNewCoords(word.Horizontal, word.Row, word.Column, i)!;

                if (playedStone.Played)
                {
                    // add stone to bag
                    playingBag.InsertStone(playedStone.Stone.Joker ? null : playedStone.Stone.Letter);

                    // update atoms in word
                    if (coords == center)
                    {
                        TryReplaceAtomHelper(true, coords.Row, coords.Column, new());
                        TryReplaceAtomHelper(false, coords.Row, coords.Column, new());
                    }
                    else
                    {
                        Adjacent? lineAdjacent = GetAdjacent(word.Horizontal, coords.Row, coords.Column);
                        bool freeBefore = i == 0 || word.Stones[i - 1].Played;
                        bool freeAfter = i == word.Stones.Length - 1 || word.Stones[i + 1].Played;
                        TryReplaceAtomHelper(word.Horizontal, coords.Row, coords.Column, lineAdjacent == null ? new(freeBefore, freeAfter) : new(freeBefore, freeAfter, lineAdjacent));

                        Adjacent? crossAdjacent = GetAdjacent(!word.Horizontal, coords.Row, coords.Column);
                        Atom currentCrossAtom = atomCrossChart[coords.Row, coords.Column];
                        TryReplaceAtomHelper(!word.Horizontal, coords.Row, coords.Column, crossAdjacent == null ? new(currentCrossAtom.FreeBefore, currentCrossAtom.FreeAfter) : new(currentCrossAtom.FreeBefore, currentCrossAtom.FreeAfter, crossAdjacent));
                    }

                    // update atoms coming across to word
                    Coords? crossCoords = GetNewCoords(!word.Horizontal, coords.Row, coords.Column, -1);
                    if (crossCoords != null)
                    {
                        Atom preCrossAtom = atomCrossChart[crossCoords.Row, crossCoords.Column];
                        Atom preLineAtom = atomLineChart[crossCoords.Row, crossCoords.Column];
                        if (preCrossAtom.Free)
                        {
                            TryReplaceAtomHelper(!word.Horizontal, crossCoords.Row, crossCoords.Column, preCrossAtom.Adjacent == null ? new(preCrossAtom.FreeBefore, true) : new(preCrossAtom.FreeBefore, true, preCrossAtom.Adjacent));
                        }
                        else
                        {
                            TryReplaceAtomHelper(!word.Horizontal, crossCoords.Row, crossCoords.Column, new(preCrossAtom.FreeBefore, true, false));
                            while (crossCoords != null && !(preLineAtom = atomLineChart[crossCoords.Row, crossCoords.Column]).Free)
                            {
                                crossCoords = GetNewCoords(!word.Horizontal, crossCoords.Row, crossCoords.Column, -1);
                            }
                        }
                        if (crossCoords != null)
                        {
                            Adjacent? crossAdjacent = GetAdjacent(word.Horizontal, crossCoords.Row, crossCoords.Column);
                            TryReplaceAtomHelper(word.Horizontal, crossCoords.Row, crossCoords.Column,
                                crossAdjacent == null ?
                                new(preLineAtom.FreeBefore, preLineAtom.FreeAfter) :
                                new(preLineAtom.FreeBefore, preLineAtom.FreeAfter, crossAdjacent));
                        }
                    }

                    // update atoms going across from word
                    crossCoords = GetNewCoords(!word.Horizontal, coords.Row, coords.Column, 1);
                    if (crossCoords != null)
                    {
                        Atom postCrossAtom = atomCrossChart[crossCoords.Row, crossCoords.Column];
                        Atom postLineAtom = atomLineChart[crossCoords.Row, crossCoords.Column];
                        if (postCrossAtom.Free)
                        {
                            TryReplaceAtomHelper(!word.Horizontal, crossCoords.Row, crossCoords.Column, postCrossAtom.Adjacent == null ? new(true, postCrossAtom.FreeAfter) : new(true, postCrossAtom.FreeAfter, postCrossAtom.Adjacent));
                        }
                        else
                        {
                            TryReplaceAtomHelper(!word.Horizontal, crossCoords.Row, crossCoords.Column, new(true, postCrossAtom.FreeAfter, false));
                            while (crossCoords != null && !(postLineAtom = atomLineChart[crossCoords.Row, crossCoords.Column]).Free)
                            {
                                crossCoords = GetNewCoords(!word.Horizontal, crossCoords.Row, crossCoords.Column, 1);
                            }
                        }
                        if (crossCoords != null)
                        {
                            Adjacent? crossAdjacent = GetAdjacent(word.Horizontal, crossCoords.Row, crossCoords.Column);
                            TryReplaceAtomHelper(word.Horizontal, crossCoords.Row, crossCoords.Column,
                                crossAdjacent == null ?
                                new(postLineAtom.FreeBefore, postLineAtom.FreeAfter) :
                                new(postLineAtom.FreeBefore, postLineAtom.FreeAfter, crossAdjacent));
                        }
                    }
                }
                else
                {
                    // update atom in word
                    bool freeBefore = i == 0 || word.Stones[i - 1].Played;
                    bool freeAfter = i == word.Stones.Length - 1 || word.Stones[i + 1].Played;
                    TryReplaceAtomHelper(word.Horizontal, coords.Row, coords.Column, new(freeBefore, freeAfter, false));
                }
            }

            // update atoms before word
            Coords? sideCoords = GetNewCoords(word.Horizontal, word.Row, word.Column, -1);
            if (sideCoords != null)
            {
                Atom currentAtom = atomLineChart[sideCoords.Row, sideCoords.Column];
                TryReplaceAtomHelper(word.Horizontal, sideCoords.Row, sideCoords.Column, currentAtom.Adjacent == null ? new(currentAtom.FreeBefore, word.Stones[0].Played) : new(currentAtom.FreeBefore, word.Stones[0].Played, currentAtom.Adjacent));

                currentAtom = atomCrossChart[sideCoords.Row, sideCoords.Column];
                Adjacent? sideAdjacent = GetAdjacent(!word.Horizontal, sideCoords.Row, sideCoords.Column);
                TryReplaceAtomHelper(!word.Horizontal, sideCoords.Row, sideCoords.Column, sideAdjacent == null ? new(currentAtom.FreeBefore, currentAtom.FreeAfter) : new(currentAtom.FreeBefore, currentAtom.FreeAfter, sideAdjacent));
            }

            // update atoms after word
            sideCoords = GetNewCoords(word.Horizontal, word.Row, word.Column, word.Stones.Length);
            if (sideCoords != null)
            {
                Atom currentAtom = atomLineChart[sideCoords.Row, sideCoords.Column];
                TryReplaceAtomHelper(word.Horizontal, sideCoords.Row, sideCoords.Column, currentAtom.Adjacent == null ? new(word.Stones[^1].Played, currentAtom.FreeAfter) : new(word.Stones[^1].Played, currentAtom.FreeAfter, currentAtom.Adjacent));

                currentAtom = atomCrossChart[sideCoords.Row, sideCoords.Column];
                Adjacent? sideAdjacent = GetAdjacent(!word.Horizontal, sideCoords.Row, sideCoords.Column);
                TryReplaceAtomHelper(!word.Horizontal, sideCoords.Row, sideCoords.Column, sideAdjacent == null ? new(currentAtom.FreeBefore, currentAtom.FreeAfter) : new(currentAtom.FreeBefore, currentAtom.FreeAfter, sideAdjacent));
            }

            // update slots
            UpdatePendingSlots(true, pendingHorizontalSlotUpdates);
            UpdatePendingSlots(false, pendingVerticalSlotUpdates);

            return true;

            void TryReplaceAtomHelper(bool horizontal, uint row, uint column, Atom newAtom)
            {
                TryReplaceAtom(horizontal, row, column, newAtom, horizontal ? pendingHorizontalSlotUpdates : pendingVerticalSlotUpdates);
            }
        }

        public IEnumerable<PlayedWord> FindPlays(List<char?> bagStones, IRule? condition = null, CancellationToken cancellationToken = default)
        {
            if (!playingBag.HasStones(bagStones))
            {
                throw new Exception(Resources.Messages.LettersNotAvailable);
            }

            Dictionary<char, uint> bagStonesDictionary = bagStones.OfType<char>().GroupBy(c => c).ToDictionary(g => g.Key, g => (uint)g.Count());
            uint bagStonesJokers = (uint)bagStones.Count(c => c == null);

            BlockingCollection<PlayedWord> results = [];
            List<Task> positionalSearches = [];

            for (uint row = 0; row < Board.Rows; row++)
            {
                for (uint column = 0; column < Board.Columns; column++)
                {
                    foreach (bool horizontal in playedWords.Count > 0 ? [true, false] : new bool[] {true})
                    {
                        IRule? slotRule;
                        WordSlot? slot = horizontal ? horizontalSlots[row, column] : verticalSlots[row, column];

                        if (slot != null)
                        {
                            IRule rule = condition == null ?
                            new AllRule(
                                new FieldRule(new(Bag, bagStones), slot.Field),
                                slotRule = slot.WordRule
                                ) :
                            new AllRule(
                                new FieldRule(new(Bag, bagStones), slot.Field),
                                condition,
                                slotRule = slot.WordRule
                                );

                            uint searchRow = row;
                            uint searchColumn = column;
                            bool searchHorizontal = horizontal;

                            positionalSearches.Add(Task.Run(() =>
                                {
                                    char?[] wordBuffer = new char?[slot.Squares.Length];
                                    foreach (string word in Dictionary.FindWords(rule, cancellationToken))
                                        {
                                            PlayedWordStone?[] playedStones = new PlayedWordStone[word.Length];

                                            // score data
                                            for (int k = 0; k < word.Length; k++)
                                            {
                                                wordBuffer[k] = word[k];
                                            }
                                            uint fullScore = CalculateScore(slot, wordBuffer.AsSpan(0, word.Length), out uint?[] letterWeights);

                                            // without jokers every new letter comes from the rack, so the word has exactly one version
                                            if (bagStonesJokers == 0)
                                            {
                                                for (int k = 0; k < word.Length; k++)
                                                {
                                                    if (slot.Field[k])
                                                    {
                                                        Coords coords = GetNewCoords(searchHorizontal, searchRow, searchColumn, k)!;
                                                        playedStones[k] = new(stones[coords.Row, coords.Column]!, false);
                                                    }
                                                    else
                                                    {
                                                        playedStones[k] = new(new(word[k]), true);
                                                    }
                                                }
                                                results.Add(new PlayedWord(searchHorizontal, searchRow, searchColumn, playedStones!, fullScore));
                                                continue;
                                            }


                                            uint totalJokers = bagStonesJokers;
                                            uint totalMandatoryJokers = 0;
                                            Dictionary<char, MandatoryJokers> mandatoryJokers = [];
                                            bool[] mandatoryJokerUsed = new bool[word.Length];
                                            foreach (var letterEntry in word.Where((c, i) => !slot.Field[i]).GroupBy(c => c).ToDictionary(g => g.Key, g => (uint)g.Count()))
                                            {
                                                if (!bagStonesDictionary.TryGetValue(letterEntry.Key, out uint count) && (count = 0) == 0 || count < letterEntry.Value)
                                                {
                                                    uint jokerCount = letterEntry.Value - count;
                                                    mandatoryJokers[letterEntry.Key] = new(jokerCount, letterEntry.Value);
                                                    totalMandatoryJokers += jokerCount;
                                                }
                                            }

                                            // backtracking to generate jokerful words
                                            uint variantScore = fullScore;
                                            int i = 0;
                                            while (i >= 0)
                                            {
                                                if (slot.Field[i])
                                                {
                                                    if (playedStones[i] == null)
                                                    {
                                                        Coords coords = GetNewCoords(searchHorizontal, searchRow, searchColumn, i)!;
                                                        playedStones[i++] = new(stones[coords.Row, coords.Column]!, false);
                                                    }
                                                    else
                                                    {
                                                        playedStones[i--] = null;
                                                    }
                                                }
                                                else
                                                {
                                                    PlayedWordStone? playedStone = playedStones[i];
                                                    char letter = word[i];
                                                    mandatoryJokers.TryGetValue(letter, out MandatoryJokers? mandatory);
                                                    if (playedStone == null)
                                                    {
                                                        if (mandatory is not null && mandatory.Jokers == mandatory.InWord)
                                                        {
                                                            mandatory.Jokers--;
                                                            totalMandatoryJokers--;
                                                            totalJokers--;
                                                            mandatoryJokerUsed[i] = true;

                                                            variantScore -= letterWeights[i]!.Value;

                                                            playedStones[i++] = new(new(letter, true), true);
                                                        }
                                                        else
                                                        {
                                                            playedStones[i++] = new(new(letter), true);
                                                        }

                                                        mandatory?.InWord -= 1;
                                                    }
                                                    else
                                                    {
                                                        if (playedStone.Stone.Joker)
                                                        {
                                                            if (mandatoryJokerUsed[i])
                                                            {
                                                                mandatory!.Jokers++;
                                                                totalMandatoryJokers++;
                                                            }
                                                            mandatory?.InWord += 1;
                                                            totalJokers++;

                                                            variantScore += letterWeights[i]!.Value;

                                                            playedStones[i--] = null;
                                                        }
                                                        else
                                                        {
                                                            if (totalJokers == 0 || (mandatory is null || mandatory.Jokers == 0) && totalMandatoryJokers == totalJokers)
                                                            {
                                                                mandatory?.InWord += 1;

                                                                playedStones[i--] = null;
                                                            }
                                                            else
                                                            {
                                                                totalJokers--;
                                                                if (mandatory?.Jokers > 0)
                                                                {
                                                                    totalMandatoryJokers--;
                                                                    mandatory.Jokers--;
                                                                    mandatoryJokerUsed[i] = true;
                                                                }
                                                                else
                                                                {
                                                                    mandatoryJokerUsed[i] = false;
                                                                }

                                                                variantScore -= letterWeights[i]!.Value;

                                                                playedStones[i++] = new(new(letter, true), true);
                                                            }
                                                        }
                                                    }
                                                }

                                                if (i == word.Length)
                                                {
                                                    results.Add(new PlayedWord(searchHorizontal, searchRow, searchColumn, [.. playedStones!], variantScore));
                                                    i--;
                                                }
                                            }
                                        }
                                }
                                , cancellationToken)
                                );
                        }
                    }
                }
            }

            Task.WhenAll(positionalSearches).ContinueWith(_ => results.CompleteAdding(), TaskScheduler.Default);

            foreach (PlayedWord playedWord in results.GetConsumingEnumerable(cancellationToken))
            {
                yield return playedWord;
            }
        }

        private uint CalculateScore(WordSlot slot, ReadOnlySpan<char?> word, out uint?[] letterWeights)
        {
            uint wordFactor = slot.Squares[word.Length - 1].WordFactor;
            letterWeights = new uint?[word.Length];
            uint score = 0;
            int newLetterCount = 0;

            for (int k = 0; k < word.Length; k++)
            {
                SquareScore square = slot.Squares[k];
                if (square.Multiplier is null)
                {
                    // stone already on the board
                    score += (square.CrossValue ?? 0) * wordFactor;
                    continue;
                }

                char? letter = word[k];
                uint letterValue = letter is char c && Bag.Letters.TryGetValue(c, out LetterDefinition? definition) ? definition.Value : 0;
                uint weight = letterValue * (wordFactor * (square.Multiplier.Type == MultiplierType.Letter ? square.Multiplier.Factor : 1) + (square.CrossValue is null ? 0 : square.Multiplier.Factor));
                letterWeights[k] = weight;
                score += weight + (square.CrossValue ?? 0);
                newLetterCount++;
            }

            if (newLetterCount == 7)
            {
                score += 50;
            }

            return score;
        }

        private Adjacent? GetAdjacent(bool horizontal, uint row, uint column)
        {
            BoardStone? currentStone = stones[row, column];

            if (currentStone != null)
            {
                return null;
            }

            BoardStone? crossStone;
            uint addedValue = 0;
            StringBuilder halfWord = new(horizontal ? (int)Board.Rows : (int)Board.Columns);
            Coords? crossCoords = GetNewCoords(!horizontal, row, column, -1);

            while (crossCoords != null)
            {
                crossStone = stones[crossCoords.Row, crossCoords.Column];
                if (crossStone == null)
                {
                    break;
                }

                halfWord.Insert(0, crossStone.Letter);
                addedValue += crossStone.Joker ? 0 : Bag.Letters[crossStone.Letter].Value;

                crossCoords = GetNewCoords(!horizontal, crossCoords.Row, crossCoords.Column, -1);
            }
            string prefix = halfWord.ToString();

            halfWord.Clear();
            crossCoords = GetNewCoords(!horizontal, row, column, 1);

            while (crossCoords != null)
            {
                crossStone = stones[crossCoords.Row, crossCoords.Column];
                if (crossStone == null)
                {
                    break;
                }

                halfWord.Append(crossStone.Letter);
                addedValue += crossStone.Joker ? 0 : Bag.Letters[crossStone.Letter].Value;

                crossCoords = GetNewCoords(!horizontal, crossCoords.Row, crossCoords.Column, 1);
            }
            string suffix = halfWord.ToString();

            if (prefix == string.Empty && suffix == string.Empty)
            {
                return null;
            }
            else
            {
                var adjacentProcessor = new CrosswordRule(prefix, suffix, Dictionary).GetProcessor();
                HashSet<char> allowedLetters = [.. Bag.Letters.Keys.Where(
                                    c =>
                                    {
                                        if (adjacentProcessor.TryPushChar(c))
                                        {
                                            adjacentProcessor.PopChar();
                                            return true;
                                        }
                                        return false;
                                    }
                                    )];

                return new Adjacent(allowedLetters, addedValue);
            }
        }

        private void TryReplaceAtom(bool horizontal, uint row, uint column, Atom newAtom, Dictionary<uint, Range> pendingDictionary)
        {
            Atom[,] atomChart = horizontal ? horizontalAtoms : verticalAtoms;
            Atom currentAtom = atomChart[row, column];

            if (newAtom.IsConnected != currentAtom.IsConnected ||
                newAtom.FreeAfter != currentAtom.FreeAfter ||
                newAtom.FreeBefore != currentAtom.FreeBefore ||
                newAtom.Free != currentAtom.Free ||
                newAtom.Adjacent == null && currentAtom.Adjacent != null ||
                newAtom.Adjacent != null && currentAtom.Adjacent == null ||
                currentAtom.Adjacent != newAtom.Adjacent && !currentAtom.Adjacent!.AllowedLetters.SetEquals(newAtom.Adjacent!.AllowedLetters)
                )
            {
                atomChart[row, column] = newAtom;

                EnqueuePendingSlotUpdates(pendingDictionary, horizontal, row, column, pendingDictionary);
            }
        }

        private void EnqueuePendingSlotUpdates(Dictionary<uint, Range> pendingDictionary, bool horizontal, uint row, uint column, Dictionary<uint, Range> slotUpdates)
        {
            WordSlot?[,] slotChart = horizontal ? horizontalSlots : verticalSlots;
            Coords? sideCoords = new(row, column);
            uint distance = 0;
            while (sideCoords != null)
            {
                if (slotChart[sideCoords.Row, sideCoords.Column]?.Squares.Length < ++distance)
                {
                    break;
                }

                sideCoords = GetNewCoords(horizontal, row, column, (int)-distance);
            }

            uint anchor = horizontal ? column : row;
            uint line = horizontal ? row : column;
            if (slotUpdates.TryGetValue(line, out Range? range))
            {
                uint from = uint.Min(anchor - (distance - 1), range.From);
                slotUpdates[line] = new(from, uint.Max(anchor, range.To) - from);
            }
            else
            {
                slotUpdates[line] = new(anchor - (distance - 1), distance - 1);
            }
        }

        private void UpdatePendingSlots(bool horizontal, Dictionary<uint, Range> pendingDictionary)
        {
            foreach (var entry in pendingDictionary)
            {
                for (uint index = entry.Value.From; index <= entry.Value.To; index++)
                {
                    UpdateSlot(horizontal, horizontal ? entry.Key : index, horizontal ? index : entry.Key);
                }
            }
            pendingDictionary.Clear();            
        }

        private void UpdateSlot(bool horizontal, uint row, uint column)
        {
            WordSlot?[,] slotChart = horizontal ? horizontalSlots : verticalSlots;
            Atom[,] atomChart = horizontal ? horizontalAtoms : verticalAtoms;

            Coords? coords = new(row, column);
            uint lettersUsed = 0;
            bool letterUsed = false;
            Stack<List<IRule>> ruleGroups = [];
            List<IRule> ruleSpan = [];
            StringBuilder blockBuilder = new();
            uint freeSquares = 0;
            bool connected = false;
            uint index = 0;
            List<SquareScore> squareScores = [];
            uint maxLength = 0;
            uint wordFactor = 1;

            do
            {
                Atom atom = atomChart[coords.Row, coords.Column];

                if (index == 0 && !atom.FreeBefore)
                {
                    slotChart[row, column] = null;
                    return;
                }

                if (atom.Free)
                {
                    if (++lettersUsed > 7)
                    {
                        break;
                    }
                    
                    if (atom.Adjacent == null)
                    {
                        if (ruleGroups.Count == 0)
                        {
                            freeSquares++;

                            if (!atom.FreeAfter)
                            {
                                ruleSpan.Add(freeSquares > 1 ? new LengthRule(freeSquares) : new CharRule());
                                freeSquares = 0;
                            }
                        }
                        else
                        {
                            ruleSpan.Add(new CharRule());
                        }
                    }
                    else
                    {
                        if (freeSquares > 0)
                        {
                            ruleSpan.Add(freeSquares > 1 ? new LengthRule(freeSquares) : new CharRule());
                            freeSquares = 0;
                        }
                        ruleSpan.Add(new SetRule(atom.Adjacent.AllowedLetters));
                    }

                    Multiplier? multiplier = Board[coords.Row, coords.Column];

                    letterUsed = true;
                    squareScores.Add(new(
                        wordFactor *= multiplier?.Type == MultiplierType.Word ? multiplier.Factor : 1,
                        multiplier ?? new(MultiplierType.Letter, 1),
                        atom.Adjacent?.AddedValue * (multiplier?.Type == MultiplierType.Word ? multiplier.Factor : 1))
                        );
                }
                else
                {
                    blockBuilder.Append(stones[coords.Row, coords.Column]!.Letter);

                    if (atom.FreeAfter)
                    {
                        ruleSpan.Add(new StringRule(blockBuilder.ToString()));
                        blockBuilder.Clear();
                    }

                    BoardStone stone = GameBoard[coords.Row, coords.Column]!;

                    squareScores.Add(new(wordFactor, null, stone.Joker ? 0 : Bag.Letters[stone.Letter].Value));
                }

                bool addRuleGroup = false;
                if (ruleGroups.Count == 0)
                {
                    connected |= atom.IsConnected;

                    if (index > 0 && connected && letterUsed && atom.FreeAfter)
                    {
                        if (freeSquares > 0)
                        {
                            ruleSpan.Add(freeSquares > 1 ? new LengthRule(freeSquares) : new CharRule());
                            freeSquares = 0;
                        }

                        addRuleGroup = true;
                    }
                }
                else
                {
                    if (letterUsed && atom.FreeAfter)
                    {
                        addRuleGroup = true;
                    }
                }

                if (addRuleGroup)
                {
                    ruleGroups.Push(ruleSpan);
                    ruleSpan = [];
                    letterUsed = false;
                    maxLength = index + 1;
                }

                coords = GetNewCoords(horizontal, coords.Row, coords.Column, 1);
                index++;
            }
            while (coords != null);

            if (ruleGroups.Count == 0)
            {
                slotChart[row, column] = null;
            }
            else
            {
                slotChart[row, column] = new(ruleGroups.Aggregate<List<IRule>, IRule?>(null, (accum, r) => accum is null ? (r.Count == 1 ? r[0] : new SequenceRule(r)) : new SequenceRule(r.Append(new OptionalRule(accum))))!, [.. squareScores.Take((int)maxLength)]);
            }
        }

        private Coords? GetNewCoords(bool horizontal, uint row, uint column, int by)
        {
            if (horizontal)
            {
                long to = column + by;
                if (to >= Board.Columns || to < 0)
                {
                    return null;
                }

                return new(row, (uint)to);
            }
            else
            {
                long to = row + by;
                if (to >= Board.Rows || to < 0)
                {
                    return null;
                }

                return new((uint)to, column);
            }
        }
    }
}
