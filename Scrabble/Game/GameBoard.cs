using static Scrabble.Game.PlayedWord;

namespace Scrabble.Game
{
    public class GameBoard(BoardStone?[,] stones) : IEquatable<GameBoard>
    {
        private readonly BoardStone?[,] stones = stones;

        public BoardStone? this[uint row, uint column] => stones[row, column];

        public bool Equals(GameBoard? other)
        {
            if (other is null)
                return false;
            if (ReferenceEquals(this, other) || ReferenceEquals(stones, other.stones))
                return true;
            if (stones.GetLength(0) != other.stones.GetLength(0) || stones.GetLength(1) != other.stones.GetLength(1))
                return false;

            for (int row = 0; row < stones.GetLength(0); row++)
                for (int column = 0; column < stones.GetLength(1); column++)
                    if (!Equals(stones[row, column], other.stones[row, column]))
                        return false;

            return true;
        }

        public override bool Equals(object? obj) => Equals(obj as GameBoard);

        public override int GetHashCode()
        {
            HashCode hash = new();
            hash.Add(stones.GetLength(0));
            hash.Add(stones.GetLength(1));
            foreach (BoardStone? stone in stones)
                hash.Add(stone);
            return hash.ToHashCode();
        }

        public static bool operator ==(GameBoard? left, GameBoard? right) => left is null ? right is null : left.Equals(right);

        public static bool operator !=(GameBoard? left, GameBoard? right) => !(left == right);
    }
}
