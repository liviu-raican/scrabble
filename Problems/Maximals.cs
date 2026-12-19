using Dictionary;
using Dictionary.Rules;
using Scrabble.Definition;
using Scrabble.Game;
using System.Runtime.CompilerServices;

namespace Problems
{
    public class Maximals
    {
        public static IEnumerable<PlayedWord> FindMaximals(Board board, PlayingBag bag, DawgxDictionary dictionary, IRule? condition = null)
        {
            ScrabbleGame game = new(board, bag.FullBag, dictionary);
            
            List<MaxScoreEntry> maxScores = [];
            Lock scoresLock = new();

            HashSet<GameBoard> analyzedBoards = [];
            Lock boardLock = new();

            foreach (PlayedWord play in FindMaximals(game, 0).ToBlockingEnumerable())
            {
                yield return play;
            }

            async IAsyncEnumerable<PlayedWord> FindMaximals(ScrabbleGame startingGame, int level, [EnumeratorCancellation] CancellationToken cancellationToken = default)
            {
                if (!MarkBoard(startingGame.GameBoard))
                {
                    yield break;
                }

                uint maxScore = 0;
                List<PlayedWord> maxPlays = [];

                foreach (PlayedWord play in startingGame.FindPlays(startingGame.PlayingBagView.AsList(), condition, cancellationToken))
                {
                    if (play.Score >= maxScore)
                    {
                        if (play.Score > maxScore)
                        {
                            maxPlays.Clear();

                            lock (scoresLock)
                            {
                                if (maxScores.Count == level)
                                {
                                    maxScores.Add(new(play.Score, new()));
                                }
                                else
                                {
                                    if (maxScores[level].Score < play.Score)
                                    {
                                        for (int i = level; i < maxScores.Count; i++)
                                        {
                                            maxScores[i].TokenSource.Cancel();
                                        }
                                        maxScores.RemoveRange(level, maxScores.Count - level);
                                        maxScores.Add(new(play.Score, new()));
                                    }
                                }
                            }
                        }
                        maxScore = play.Score;
                        maxPlays.Add(play);
                    }
                }

                if (maxPlays.Count == 0)
                {
                    yield break;
                }

                MaxScoreEntry levelEntry;
                lock (scoresLock)
                {
                    levelEntry = maxScores[level];
                }

                if (levelEntry.Score > maxScore)
                {
                    yield break;
                }

                if (maxPlays.Count == 1)
                {
                    yield return maxPlays[0];
                }

                List<List<PlayedWord>> branches = [];
                foreach (PlayedWord play in maxPlays)
                {
                    ScrabbleGame branchedGame = new(startingGame);
                    branchedGame.PlayWord(play.Horizontal, play.Row, play.Column, [.. play.Stones.Select(s => s.Stone)]);

                    List<PlayedWord> branch = [];
                    await foreach (PlayedWord laterPlay in FindMaximals(branchedGame, level + 1, levelEntry.TokenSource.Token))
                    {
                        branch.Add(laterPlay);
                    }
                    branches.Add(branch);
                }

                for (int b = 0; b < branches.Count; b++)
                {
                    List<PlayedWord> branch = branches[b];

                    bool obsolete = false;
                    lock (scoresLock)
                    {

                        if (level + 1 + branch.Count < maxScores.Count)
                        {
                            continue;
                        }

                        for (int i = 0; i < branch.Count; i++)
                        {
                            PlayedWord play = branch[i];
                            if (play.Score < maxScores[level + 1 + i].Score)
                            {
                                obsolete = true;
                                break;
                            }
                        }
                    }

                    if (!obsolete)
                    {
                        if (maxPlays.Count > 1)
                        {
                            yield return maxPlays[b];
                        }
                        foreach (PlayedWord play in branch)
                        {
                            yield return play;
                        }
                        break;
                    }
                }

            }

            bool MarkBoard(GameBoard board)
            {
                lock(boardLock)
                {
                    return analyzedBoards.Add(board);
                }
            }
        }

        private record MaxScoreEntry(uint Score, CancellationTokenSource TokenSource);
    }
}
