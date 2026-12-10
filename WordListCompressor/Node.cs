namespace WordListCompressor
{
    record Node(char Letter, LetterGroup? Children, bool IsLastSibling);
}
