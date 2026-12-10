using System.Diagnostics;
using WordListCompressor;

const string FILE_EXTENSION = "dawgx";
const string DEFAULT_OUTPUT_FILENAME = $"dictionary.{FILE_EXTENSION}";

static LetterGroup WordListToLetterGroup(string[] words)
{
    Stopwatch totalStopwatch = Stopwatch.StartNew();

    LetterGroup startGroup = new();
    Dictionary<LetterGroup, Dictionary<char, HashSet<LetterGroup>>> parents = new() { { startGroup, [] } };
    Dictionary<char, HashSet<LetterGroup>> leafParents = [];
    Dictionary<LetterGroup, HashSet<char>> zipperGroups = [];
    HashSet<char> zipperLeaves = [];

    // first pass: create the trie structure
    uint totalGroups = 1;
    foreach (string word in words)
    {
        LetterGroup currentGroup = startGroup;

        for (int i = 0; i < word.Length; i++)
        {
            char letter = word[i];
            bool isFinalLetter = i == word.Length - 1;

            if (isFinalLetter)
            {
                currentGroup.AddLeaf(letter);

                if (!leafParents.TryGetValue(letter, out HashSet<LetterGroup>? groupList))
                {
                    leafParents[letter] = groupList = [];
                    zipperLeaves.Add(letter);
                }
                groupList.Add(currentGroup);
            }
            else
            {
                if (!currentGroup.InternalLetters.TryGetValue(letter, out LetterGroup? nextGroup))
                {
                    currentGroup.AddInternal(letter, nextGroup = new());
                    parents[nextGroup] = new()
                    {
                        {letter, new([currentGroup]) }
                    };
                    totalGroups++;
                }
                currentGroup = nextGroup;
            }
        }
    }

    Console.WriteLine($"Initial trie built in {totalStopwatch.ElapsedMilliseconds}ms with {totalGroups} groups.");

    // second pass: compress the trie structure into a DAWG
    uint setGroupsJoined;
    bool zipperGroupsStage = false;
    Stopwatch leavesStopwatch = Stopwatch.StartNew();
    while (zipperLeaves.Count > 0 || zipperGroups.Count > 0)
    {
        if (zipperLeaves.Count > 0)
        {
            char leaf = zipperLeaves.First();
            zipperLeaves.Remove(leaf);

            Console.WriteLine($"Joining groups on leaf {leaf}...");
            
            setGroupsJoined = 0;
            Stopwatch leafStopwatch = Stopwatch.StartNew();
            JoinGroupSet(leafParents[leaf]);
            leafStopwatch.Stop();
            totalGroups -= setGroupsJoined;

            ClearCurrentLine();
            Console.WriteLine($"Joined {setGroupsJoined} groups on leaf {leaf} in {leafStopwatch.ElapsedMilliseconds / 1000.0:F2}s.");
        }
        else
        {
            KeyValuePair<LetterGroup, HashSet<char>> groupEntry = zipperGroups.First();
            char node = groupEntry.Value.First();

            groupEntry.Value.Remove(node);
            if (groupEntry.Value.Count == 0)
            {
                zipperGroups.Remove(groupEntry.Key);
            }

            if (!zipperGroupsStage)
            {
                zipperGroupsStage = true;
                leavesStopwatch.Stop();
                Console.WriteLine($"Leaves processed in {leavesStopwatch.ElapsedMilliseconds / 1000.0:F2}s.");
                Console.WriteLine($"{totalGroups} groups remaining after {totalStopwatch.ElapsedMilliseconds / 1000.0:F2}s.");
            }

            setGroupsJoined = 0;
            JoinGroupSet(parents[groupEntry.Key][node]);

            if (setGroupsJoined > 0)
            {
                totalGroups -= setGroupsJoined;
                ClearCurrentLine();
                Console.WriteLine($"{totalGroups} groups remaining after {totalStopwatch.ElapsedMilliseconds / 1000.0:F2}s.");
            }
        }
    }

    totalStopwatch.Stop();
    Console.WriteLine($"DAWG built in {totalStopwatch.ElapsedMilliseconds / 1000.0:F2}s with {totalGroups} groups.");

    return startGroup;

    void JoinGroupSet(HashSet<LetterGroup> groupSet)
    {
        // compute chain lengths once to avoid repeated recursion in GetChainLength
        var ordered = groupSet.Select(g => (Group: g, Len: GetChainLength(g.Head)))
            .OrderBy(x => x.Len)
            .Select(x => x.Group);
        LinkedList<LetterGroup> setAsList = new(ordered);
        LinkedListNode<LetterGroup>? node1 = setAsList.First!;
        int count = groupSet.Count;
        while (node1 != null)
        {
            LinkedListNode<LetterGroup>? node2 = node1.Next;
            while (node2 != null)
            {
                LetterGroup? joinedNode = JoinGroups(node1.Value, node2.Value);

                if (joinedNode != null)
                {
                    node1.Value = joinedNode;
                    node2 = node2.Previous;
                    setAsList.Remove(node2!.Next!);

                    setGroupsJoined++;
                }

                node2 = node2.Next;
            }

            node1 = node1.Next;
        }
    }

    LetterGroup? JoinGroups(LetterGroup g1, LetterGroup g2)
    {
        LetterGroup? group1 = g1.Tail;
        LetterGroup? group2 = g2.Tail;

        // The letters of each side still to match: null for all of the group's own,
        // or what is left of them once an earlier step matched the rest.
        char[]? leaves1 = null;
        KeyValuePair<char, LetterGroup>[]? internal1 = null;
        char[]? leaves2 = null;
        KeyValuePair<char, LetterGroup>[]? internal2 = null;
        bool? group1Original = null;
        Dictionary<LetterGroup, IPendingGroup>? replacements = null;
        Queue<(IPendingGroup Pending, LetterGroup? StealParents, LetterGroup OriginalGroup, LetterGroup? Sibling)>? elements = null;

        // Nothing in this method may be captured by a lambda or turned into a delegate: that would make the compiler
        // allocate a closure object at the start of every call, including the calls that return null.

        do
        {
            if (group1 != null && group2 != null)
            {
                // both sides are whole groups: one must hold all the other's letters, which the masks can rule out at once
                if (group1Original is null && !MasksAllowJoin(group1, group2))
                {
                    return null;
                }

                int leafCount1 = LeafCount(group1, leaves1);
                int internalCount1 = InternalCount(group1, internal1);
                int leafCount2 = LeafCount(group2, leaves2);
                int internalCount2 = InternalCount(group2, internal2);
                int size1 = leafCount1 + internalCount1;
                int size2 = leafCount2 + internalCount2;

                if (size1 > size2 || size1 == size2 && group1Original == false)
                {
                    (group2, group1) = (group1, group2);
                    (leaves2, leaves1) = (leaves1, leaves2);
                    (internal2, internal1) = (internal1, internal2);
                    (leafCount2, leafCount1) = (leafCount1, leafCount2);
                    (internalCount2, internalCount1) = (internalCount1, internalCount2);
                    (size2, size1) = (size1, size2);
                    group1Original = !group1Original;
                }

                // group1 must fit inside group2: compare the counts, then look up group1's letters in group2,
                // stopping at the first one missing, before anything is allocated
                if (leafCount1 > leafCount2
                    || internalCount1 > internalCount2
                    || leafCount1 > 0 && !LeavesSubset(group1, leaves1, group2, leaves2)
                    || internalCount1 > 0 && !InternalSubset(group1, internal1, group2, internal2, replacements))
                {
                    return null;
                }

                // two whole groups of equal size that passed are equal, so the check above holds both ways round:
                // only now look up which one keeps more parents
                if (size1 == size2 && group1Original is null && parents[group2].Count > parents[group1].Count)
                {
                    // both are whole groups, so there are no leftovers to swap
                    (group2, group1) = (group1, group2);
                }

                char[]? ownLeaves = leafCount1 == 0
                    ? leaves2
                    : leafCount1 == leafCount2 ? [] : LeafDifference(group2, leaves2, group1, leaves1, leafCount2 - leafCount1);

                KeyValuePair<char, LetterGroup>[]? ownInternal = internalCount1 == 0
                    ? internal2
                    : internalCount1 == internalCount2 ? [] : InternalDifference(group2, internal2, group1, internal1, internalCount2 - internalCount1);

                elements ??= [];

                if (group1Original == false)
                {
                    replacements ??= [];
                    PendingCollections newElement = new(group1, internal1, leaves1, replacements);
                    elements.Enqueue((newElement, group1, group1, group2));

                    replacements[group1] = newElement;

                    leaves2 = ownLeaves;
                    internal2 = ownInternal;

                    group1Original = true;
                }
                else
                {
                    PendingLetterGroup newElement = new(group1);

                    if (size2 > size1)
                    {
                        elements.Enqueue((newElement, null, group1, group2));

                        leaves2 = ownLeaves;
                        internal2 = ownInternal;

                        group1Original = true;
                    }
                    else
                    {
                        replacements ??= [];
                        replacements[group2] = newElement;

                        elements.Enqueue((newElement, group2, group1, group2));

                        group2 = group2.PreviousEntry;
                        leaves2 = null;
                        internal2 = null;

                        group1Original = null;
                    }
                }

                group1 = group1.PreviousEntry;
                leaves1 = null;
                internal1 = null;
            }
            else
            {
                if (group1 is null)
                {
                    group1 = group2;
                    group2 = null;
                    leaves1 = leaves2;
                    internal1 = internal2;
                    group1Original = !group1Original;
                }

                if (group1Original == false)
                {
                    replacements ??= [];
                    PendingCollections newElement = new(group1!, internal1, leaves1, replacements);

                    replacements[group1!] = newElement;

                    elements!.Enqueue((newElement, group1, group1!, null));
                }
                else
                {
                    PendingLetterGroup newElement = new(group1!);

                    elements!.Enqueue((newElement, null, group1!, null));
                }

                group1 = group1!.PreviousEntry;
                leaves1 = null;
                internal1 = null;
                group1Original = true;
            }
        }
        while (group1 != null || group2 != null);

        LetterGroup? newChain = null;
        foreach (var (pending, stealParents, original, sibling) in elements)
        {
            LetterGroup newGroup = pending.GetGroup();
            newGroup.NextEntry = newChain;
            newChain = newGroup;

            if (stealParents != null)
            {
                Dictionary<char, HashSet<LetterGroup>> stolenParents = parents[stealParents];

                // steal the parents from the old group to the new group
                if (newGroup == original)
                {
                    zipperGroups.TryGetValue(original, out HashSet<char>? existingZipperGroup);

                    // letters of the absorbed group still waiting to be zipped now wait on the surviving group:
                    // left under the absorbed group, they would outlive its entry in parents
                    if (zipperGroups.Remove(stealParents, out HashSet<char>? stolenZipperChars))
                    {
                        if (existingZipperGroup == null)
                        {
                            zipperGroups[newGroup] = existingZipperGroup = stolenZipperChars;
                        }
                        else
                        {
                            existingZipperGroup.UnionWith(stolenZipperChars);
                        }
                    }

                    if (stolenParents.Count > 0)
                    {
                        Dictionary<char, HashSet<LetterGroup>> existingParents = parents[original];
                        foreach (var (letter, parentSet) in stolenParents)
                        {
                            if (existingParents.TryGetValue(letter, out HashSet<LetterGroup>? existingSet))
                            {
                                existingSet.UnionWith(parentSet);

                                if (existingZipperGroup == null)
                                {
                                    zipperGroups[newGroup] = existingZipperGroup = [letter];
                                }
                                else
                                {
                                    existingZipperGroup.Add(letter);
                                }
                            }
                            else
                            {
                                existingParents[letter] = parentSet;
                            }
                        }
                    }
                }
                else
                {
                    parents[newGroup] = stolenParents;

                    // update the son's parents lists to contain the new group and not the original
                    foreach (var entry in newGroup.InternalLetters)
                    {
                        HashSet<LetterGroup> parentSet = parents[entry.Value][entry.Key];
                        parentSet.Remove(original);
                        parentSet.Add(newGroup);
                    }

                    // update leafParents to contain the new group and not the original
                    foreach (char leaf in newGroup.Leaves)
                    {
                        HashSet<LetterGroup> parentSet = leafParents[leaf];
                        parentSet.Remove(original);
                        parentSet.Add(newGroup);
                    }

                    if (zipperGroups.TryGetValue(stealParents, out HashSet<char>? zipperChars))
                    {
                        zipperGroups[newGroup] = zipperChars;
                        zipperGroups.Remove(stealParents);
                    }
                }

                // update the parents to point to the new group instead of the old group
                foreach (var (letter, parentSet) in stolenParents)
                {
                    foreach (LetterGroup parent in parentSet)
                    {
                        parent.SetInternal(letter, newGroup);
                    }
                }

                // remove the old group from the parents dictionary
                parents.Remove(stealParents);

            }

            if (sibling != null)
            {
                // remove the sibling from the new group's parents
                foreach (var entry in newGroup.InternalLetters)
                {
                    parents[entry.Value][entry.Key].Remove(sibling);
                }

                // remove the sibling from the new group's leaf parents
                foreach (char leaf in newGroup.Leaves)
                {
                    leafParents[leaf].Remove(sibling);
                }
            }
        }

        // there is a start group, update it in case it was removed
        if (g1.Head == startGroup)
        {
            startGroup = newChain!;
        }
        else
        {
            if (g2.Head == startGroup)
            {
                startGroup = newChain!;
            }
        }

        return newChain;

        // Necessary (not sufficient) condition for the first step of a join: one group's leaves and internal letters
        // are all among the other group's. A bit set in one mask but not in the other proves a letter is missing.
        static bool MasksAllowJoin(LetterGroup a, LetterGroup b)
        {
            bool aInB = ((a.LeafMask & ~b.LeafMask) | (a.InternalMask & ~b.InternalMask)) == 0;
            bool bInA = ((b.LeafMask & ~a.LeafMask) | (b.InternalMask & ~a.InternalMask)) == 0;
            return aInB || bInA;
        }

        // A side's letters are its group's own when rest is null, otherwise the ones an earlier step left over (rest).
        static int LeafCount(LetterGroup group, char[]? rest) => rest?.Length ?? group.Leaves.Count;

        static int InternalCount(LetterGroup group, KeyValuePair<char, LetterGroup>[]? rest) => rest?.Length ?? group.InternalLetters.Count;

        static bool ContainsLeaf(LetterGroup group, char[]? rest, char leaf) =>
            rest is null ? group.Leaves.Contains(leaf) : Array.IndexOf(rest, leaf) >= 0;

        static bool TryGetInternal(LetterGroup group, KeyValuePair<char, LetterGroup>[]? rest, char letter, out LetterGroup? target)
        {
            if (rest is null)
            {
                return group.InternalLetters.TryGetValue(letter, out target);
            }

            foreach (var (key, value) in rest)
            {
                if (key == letter)
                {
                    target = value;
                    return true;
                }
            }

            target = null;
            return false;
        }

        // every leaf of the small side is in the big side; stops at the first one that is not
        static bool LeavesSubset(LetterGroup small, char[]? smallRest, LetterGroup big, char[]? bigRest)
        {
            if (smallRest is null)
            {
                foreach (char leaf in small.Leaves)
                {
                    if (!ContainsLeaf(big, bigRest, leaf))
                    {
                        return false;
                    }
                }
            }
            else
            {
                foreach (char leaf in smallRest)
                {
                    if (!ContainsLeaf(big, bigRest, leaf))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        // every internal letter of the small side is in the big side, leading to the same group, or to two groups that become the same one
        static bool InternalSubset(LetterGroup small, KeyValuePair<char, LetterGroup>[]? smallRest, LetterGroup big, KeyValuePair<char, LetterGroup>[]? bigRest, Dictionary<LetterGroup, IPendingGroup>? replacements)
        {
            if (smallRest is null)
            {
                foreach (var (letter, target) in small.InternalLetters)
                {
                    if (!HasSameTarget(big, bigRest, letter, target, replacements))
                    {
                        return false;
                    }
                }
            }
            else
            {
                foreach (var (letter, target) in smallRest)
                {
                    if (!HasSameTarget(big, bigRest, letter, target, replacements))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        static bool HasSameTarget(LetterGroup group, KeyValuePair<char, LetterGroup>[]? rest, char letter, LetterGroup target, Dictionary<LetterGroup, IPendingGroup>? replacements)
        {
            if (!TryGetInternal(group, rest, letter, out LetterGroup? other))
            {
                return false;
            }
            if (other == target)
            {
                return true;
            }

            IPendingGroup? pending = GetPending(target, replacements);
            return pending is not null && pending == GetPending(other!, replacements);
        }

        // the big side's leaves that the small side lacks; called only once the small side is known to be a subset, so count is exact
        static char[] LeafDifference(LetterGroup big, char[]? bigRest, LetterGroup small, char[]? smallRest, int count)
        {
            char[] difference = new char[count];
            int i = 0;
            if (bigRest is null)
            {
                foreach (char leaf in big.Leaves)
                {
                    if (!ContainsLeaf(small, smallRest, leaf))
                    {
                        difference[i++] = leaf;
                    }
                }
            }
            else
            {
                foreach (char leaf in bigRest)
                {
                    if (!ContainsLeaf(small, smallRest, leaf))
                    {
                        difference[i++] = leaf;
                    }
                }
            }
            return difference;
        }

        // the big side's internal letters that the small side lacks; once it is known to be a subset, those with letters it has match it
        static KeyValuePair<char, LetterGroup>[] InternalDifference(LetterGroup big, KeyValuePair<char, LetterGroup>[]? bigRest, LetterGroup small, KeyValuePair<char, LetterGroup>[]? smallRest, int count)
        {
            KeyValuePair<char, LetterGroup>[] difference = new KeyValuePair<char, LetterGroup>[count];
            int i = 0;
            if (bigRest is null)
            {
                foreach (KeyValuePair<char, LetterGroup> entry in big.InternalLetters)
                {
                    if (!TryGetInternal(small, smallRest, entry.Key, out _))
                    {
                        difference[i++] = entry;
                    }
                }
            }
            else
            {
                foreach (KeyValuePair<char, LetterGroup> entry in bigRest)
                {
                    if (!TryGetInternal(small, smallRest, entry.Key, out _))
                    {
                        difference[i++] = entry;
                    }
                }
            }
            return difference;
        }
    }

    static IPendingGroup? GetPending(LetterGroup originalTarget, Dictionary<LetterGroup, IPendingGroup>? replacements)
    {
        return replacements is not null && replacements.TryGetValue(originalTarget, out IPendingGroup? target) ? target : null;
    }

    static int GetGroupLength(LetterGroup? group)
    {
        return group == null ? 0 : group.InternalLetters.Count + group.Leaves.Count;
    }

    static int GetChainLength(LetterGroup? group)
    {
        return group == null ? 0 : (GetGroupLength(group) + GetChainLength(group.NextEntry));
    }

    static void ClearCurrentLine()
    {
        int top = Console.CursorTop - 1;
        Console.SetCursorPosition(0, top);                    // go to the previous line, column 0
        Console.Write(new string(' ', Console.BufferWidth));  // overwrite it with spaces
        Console.SetCursorPosition(0, top);                    // back to column 0 of that line
    }
}

/// <summary>
/// 7 bits: letter count (L), J = bit count of L
/// 16 bits: first letter (F)
/// 4 bits: bit count of alphabet span (B)
/// L* B bits: letter - F
/// 5 bits: node index bit count (N)
/// K* (J+N+1) bits: letter index, node index (1-based), is last sibling
/// </summary>
static byte[] SerializeLetterGroup(LetterGroup letterGroup)
{
    HashSet<char> alphabet = [];

    LinkedList<Node> nodeList = [];
    LinkedListNode<Node>? nodeListNode = null;
    Dictionary<LetterGroup, int> letterGroupIndices = [];
    LetterGroup? childrenToAdd = letterGroup.Head;
    HashSet<LetterGroup> letterGroupsBin = [childrenToAdd];

    do
    {
        do
        {
            letterGroupIndices[childrenToAdd!] = nodeList.Count;

            Dictionary<char, LetterGroup>.Enumerator childrenEnumerator = childrenToAdd!.InternalLetters.GetEnumerator();
            if (childrenEnumerator.MoveNext())
            {
                bool isLastInternalNode;
                do
                {
                    KeyValuePair<char, LetterGroup> current = childrenEnumerator.Current;
                    isLastInternalNode = !childrenEnumerator.MoveNext();
                    nodeList.AddLast(new Node(current.Key, current.Value, childrenToAdd.NextEntry == null && childrenToAdd.Leaves.Count == 0 && isLastInternalNode));
                    alphabet.Add(current.Key);
                }
                while (!isLastInternalNode);
            }

            HashSet<char>.Enumerator leavesEnumerator = childrenToAdd.Leaves.GetEnumerator();
            if (leavesEnumerator.MoveNext())
            {
                bool isLastLeaf;
                do
                {
                    char current = leavesEnumerator.Current;
                    isLastLeaf = !leavesEnumerator.MoveNext();
                    nodeList.AddLast(new Node(current, null, childrenToAdd.NextEntry == null && isLastLeaf));
                    alphabet.Add(current);
                }
                while (!isLastLeaf);
            }

            childrenToAdd = childrenToAdd.NextEntry;
        }
        while (childrenToAdd != null);

        do
        {
            nodeListNode = nodeListNode == null ? nodeList.First : nodeListNode.Next;
        }
        while (nodeListNode != null && (nodeListNode.Value.Children == null || !letterGroupsBin.Add(nodeListNode.Value.Children.Head)));

        if (nodeListNode != null)
        {
            childrenToAdd = nodeListNode.Value.Children!.Head;
        }

    } while (nodeListNode != null);

    int nodeCount = nodeList.Count;
    int letterCount = alphabet.Count;
    char firstLetter = alphabet.Min();
    int alphabetSpan = alphabet.Max() - firstLetter + 1;
    byte alphabetSpanBitCount = BitCount(alphabetSpan);
    byte letterIndexBitCount = BitCount(letterCount);
    byte nodeIndexBitCount = BitCount(nodeCount + 1);

    ByteArrayBuilder nodesBytesBuilder = new(32 + alphabetSpanBitCount * letterCount + nodeCount * (letterIndexBitCount + nodeIndexBitCount + 1));

    nodesBytesBuilder.AppendBits(letterCount, 7);
    nodesBytesBuilder.AppendBits(firstLetter, 16);
    nodesBytesBuilder.AppendBits(alphabetSpanBitCount, 4);

    // Nodes store a letter's index in this list (not its offset from firstLetter), so alphabets
    // with gaps or letters beyond Z (Ä, Ñ, ...) fit in letterIndexBitCount. For a contiguous A-Z
    // alphabet the index equals the offset, so such files are unchanged.
    List<char> listedAlphabet = [.. alphabet.Order()];
    Dictionary<char, int> letterIndices = listedAlphabet.Select((letter, index) => (letter, index)).ToDictionary(x => x.letter, x => x.index);
    foreach (char letter in listedAlphabet)
    {
        nodesBytesBuilder.AppendBits(letter - firstLetter, alphabetSpanBitCount);
    }

    nodesBytesBuilder.AppendBits(nodeIndexBitCount, 5);

    int currentIndex = 1;
    int maxForward = 0;
    int maxBackward = 0;
    foreach (Node nodeEntry in nodeList)
    {
        int absoluteIndex = nodeEntry.Children == null ? 0 : letterGroupIndices[nodeEntry.Children] + 1;

        nodesBytesBuilder.AppendBits(letterIndices[nodeEntry.Letter], letterIndexBitCount);
        nodesBytesBuilder.AppendBits(absoluteIndex, nodeIndexBitCount);
        nodesBytesBuilder.AppendBits(nodeEntry.IsLastSibling ? 1 : 0, 1);

        if (absoluteIndex != 0)
        {
            if (absoluteIndex > currentIndex)
            {
                maxForward = Math.Max(maxForward, absoluteIndex - currentIndex);
            }
            else
            {
                if (absoluteIndex < currentIndex)
                {
                    maxBackward = Math.Max(maxBackward, currentIndex - absoluteIndex);
                }
            }
        }

        currentIndex++;
    }

    Console.WriteLine($"Between {-maxBackward} and {maxForward}. Current bit count for indices is {nodeIndexBitCount}.");
    Console.WriteLine($"Chains: {letterGroupsBin.Count}.");

    return nodesBytesBuilder.ToByteArray();

    static byte BitCount(int value)
    {
        return (byte)Math.Ceiling(Math.Log2(value));
    }
}

if (args.Length < 1)
{
    Console.WriteLine($"Usage: DAWGCompressor.exe [input file] [output file name (def. {DEFAULT_OUTPUT_FILENAME})] | --compare [input file]");
    return 1;
}

string inputFilename = args[0];
string outputFilename = args.Length > 1 ? args[1] : DEFAULT_OUTPUT_FILENAME;

string[] words = File.ReadAllLines(inputFilename);

LetterGroup wordStructure = WordListToLetterGroup(words);

File.WriteAllBytes(outputFilename, SerializeLetterGroup(wordStructure));

return 0;

record GroupComparison(LetterGroup Intersection, LetterGroup Difference, bool Reversed);

interface IPendingGroup
{
    LetterGroup GetGroup();
}

record PendingLetterGroup(LetterGroup Group) : IPendingGroup
{
    public LetterGroup GetGroup() => Group;
}

/// <summary>
/// A group to build once the join succeeds, from the letters of <paramref name="Source"/>, or from the ones left over
/// (<paramref name="RestInternal"/>, <paramref name="RestLeaves"/>) where those are given. Targets that the join replaces
/// are looked up in <paramref name="Replacements"/> then, so replacements added after this one still apply.
/// </summary>
record PendingCollections(LetterGroup Source, KeyValuePair<char, LetterGroup>[]? RestInternal, char[]? RestLeaves, Dictionary<LetterGroup, IPendingGroup> Replacements) : IPendingGroup
{
    private LetterGroup? group;

    public LetterGroup GetGroup() => group ??= Build();

    private LetterGroup Build()
    {
        Dictionary<char, LetterGroup> internalLetters;
        if (RestInternal is null)
        {
            internalLetters = new(Source.InternalLetters.Count);
            foreach (var (letter, target) in Source.InternalLetters)
            {
                internalLetters.Add(letter, GetTrueTarget(target));
            }
        }
        else
        {
            internalLetters = new(RestInternal.Length);
            foreach (var (letter, target) in RestInternal)
            {
                internalLetters.Add(letter, GetTrueTarget(target));
            }
        }

        HashSet<char> leaves = RestLeaves is null ? [.. Source.Leaves] : [.. RestLeaves];

        return new(internalLetters, leaves);
    }

    private LetterGroup GetTrueTarget(LetterGroup originalTarget) =>
        Replacements.TryGetValue(originalTarget, out IPendingGroup? pending) ? pending.GetGroup() : originalTarget;
}