using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace WordListCompressor
{
    internal class LetterGroup
    {
        private LetterGroup? nextEntry;
        private LetterGroup? previousEntry;
        private LetterGroup head;
        private LetterGroup tail;

        internal LetterGroup? NextEntry
        {
            get => nextEntry;
            set
            {
                if (nextEntry != null)
                {
                    nextEntry.previousEntry = null;
                    nextEntry.Head = nextEntry;
                }

                nextEntry = value;

                if (nextEntry == null)
                {
                    Tail = this;
                }
                else
                {
                    nextEntry.previousEntry?.NextEntry = null;
                    nextEntry.previousEntry = this;
                    nextEntry.Head = head;
                    Tail = nextEntry.Tail;
                }
            }
        }
        internal LetterGroup? PreviousEntry
        {
            get => previousEntry;
            set
            {
                if (previousEntry != null)
                {
                    previousEntry.nextEntry = null;
                    previousEntry.Tail = previousEntry;
                }

                previousEntry = value;

                if (previousEntry == null)
                {
                    Head = this;
                }
                else
                {
                    previousEntry.nextEntry?.PreviousEntry = null;
                    previousEntry.nextEntry = this;
                    previousEntry.Tail = tail;
                    Head = previousEntry.Head;
                }
            }
        }
        internal LetterGroup Head
        {
            get => head;
            private set
            {
                head = value;
                nextEntry?.Head = value;
            }
        }
        internal LetterGroup Tail
        {
            get => tail;
            private set
            {
                tail = value;
                previousEntry?.Tail = value;
            }
        }

        private readonly Dictionary<char, LetterGroup> internalLetters;
        private readonly HashSet<char> leaves;

        /// <summary>The letters that lead on to another group, and the group each leads to. Read-only: change them through <see cref="AddInternal"/> and <see cref="SetInternal"/>.</summary>
        internal InternalLetterMap InternalLetters => new(internalLetters);

        /// <summary>The letters that end a word. Read-only: add them through <see cref="AddLeaf"/>.</summary>
        internal LeafSet Leaves => new(leaves);

        /// <summary>
        /// One bit per letter (<see cref="LetterBit"/>) of <see cref="Leaves"/> and of the keys of <see cref="InternalLetters"/>.
        /// A mask that is not a subset of another proves the sets are not; a mask that is a subset proves nothing,
        /// because past 64 distinct letters some letters share a bit. Every method that changes the letters keeps them up to date.
        /// </summary>
        internal ulong LeafMask { get; private set; }
        internal ulong InternalMask { get; private set; }

        /// <summary>
        /// Bit position + 1 of every char seen so far, 0 for a char not seen yet. Any char can be a letter, not only A–Z:
        /// each new one gets the next free bit, in order of first appearance, so the first 64 distinct letters
        /// (the common ones, in practice) have a bit of their own and only later, rarer ones share a bit.
        /// </summary>
        private static readonly byte[] letterBits = new byte[char.MaxValue + 1];
        private static int distinctLetters = 0;

        internal static ulong LetterBit(char letter)
        {
            int bit = letterBits[letter];
            if (bit == 0)
            {
                bit = distinctLetters++ % 64 + 1;
                letterBits[letter] = (byte)bit;
            }
            return 1UL << (bit - 1);
        }

        internal void AddLeaf(char letter)
        {
            leaves.Add(letter);
            LeafMask |= LetterBit(letter);
        }

        /// <summary>Adds a letter leading to <paramref name="target"/>; throws if the group already has that letter.</summary>
        internal void AddInternal(char letter, LetterGroup target)
        {
            internalLetters.Add(letter, target);
            InternalMask |= LetterBit(letter);
        }

        /// <summary>Makes <paramref name="letter"/> lead to <paramref name="target"/>, adding the letter if the group lacks it.</summary>
        internal void SetInternal(char letter, LetterGroup target)
        {
            internalLetters[letter] = target;
            InternalMask |= LetterBit(letter);
        }

        /// <summary>
        /// The group takes ownership of the collections passed in: the caller must not keep them, nor change them afterwards.
        /// </summary>
        internal LetterGroup(Dictionary<char, LetterGroup>? internalLetters = null, HashSet<char>? leaves = null)
        {
            head = this;
            tail = this;

            this.internalLetters = internalLetters ?? [];
            this.leaves = leaves ?? [];

            foreach (char letter in this.leaves)
            {
                LeafMask |= LetterBit(letter);
            }
            foreach (char letter in this.internalLetters.Keys)
            {
                InternalMask |= LetterBit(letter);
            }
        }
    }

    /// <summary>
    /// Read-only view of a group's internal letters. Allocates nothing: <c>foreach</c> on it uses the dictionary's own
    /// struct enumerator. Used through one of its interfaces (LINQ, for instance) it is boxed, so keep that off hot paths.
    /// </summary>
    internal readonly struct InternalLetterMap : IReadOnlyCollection<KeyValuePair<char, LetterGroup>>
    {
        private readonly Dictionary<char, LetterGroup> letters;

        internal InternalLetterMap(Dictionary<char, LetterGroup> letters) => this.letters = letters;

        public int Count => letters.Count;

        public bool ContainsKey(char letter) => letters.ContainsKey(letter);

        public bool TryGetValue(char letter, [MaybeNullWhen(false)] out LetterGroup target) => letters.TryGetValue(letter, out target);

        public Dictionary<char, LetterGroup>.KeyCollection Keys => letters.Keys;

        public Dictionary<char, LetterGroup>.Enumerator GetEnumerator() => letters.GetEnumerator();

        IEnumerator<KeyValuePair<char, LetterGroup>> IEnumerable<KeyValuePair<char, LetterGroup>>.GetEnumerator() => letters.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => letters.GetEnumerator();
    }

    /// <summary>
    /// Read-only view of a group's leaves. Allocates nothing: <c>foreach</c> on it uses the set's own
    /// struct enumerator. Used through one of its interfaces (LINQ, for instance) it is boxed, so keep that off hot paths.
    /// </summary>
    internal readonly struct LeafSet : IReadOnlyCollection<char>
    {
        private readonly HashSet<char> leaves;

        internal LeafSet(HashSet<char> leaves) => this.leaves = leaves;

        public int Count => leaves.Count;

        public bool Contains(char leaf) => leaves.Contains(leaf);

        public HashSet<char>.Enumerator GetEnumerator() => leaves.GetEnumerator();

        IEnumerator<char> IEnumerable<char>.GetEnumerator() => leaves.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => leaves.GetEnumerator();
    }
}
