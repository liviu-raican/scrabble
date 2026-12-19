namespace Scrabble.Game
{
    public class PlayingBagView(PlayingBag playingBag)
    {
        public uint this[char? letter] => playingBag.GetStoneCount(letter);
        public List<char?> AsList()
        {
            return [.. playingBag.FullBag.Letters.Keys.SelectMany(l => Enumerable.Repeat<char?>(l, (int)this[l])).Concat(Enumerable.Repeat<char?>(null, (int)playingBag.GetStoneCount(null)))];
        }
    }
}
