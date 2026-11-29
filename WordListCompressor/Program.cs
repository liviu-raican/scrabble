using DAWGCompressor;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

const string FILE_EXTENSION = "dawgx";
const string DEFAULT_OUTPUT_FILENAME = $"dictionary.{FILE_EXTENSION}";

static LetterGroup WordListToLetterGroup(string[] words)
{
    LetterGroup startGroup = new();
    Dictionary<LetterGroup, Dictionary<char, HashSet<LetterGroup>>> parents = new() { { startGroup, [] } };
    Dictionary<char, HashSet<LetterGroup>> leafParents = [];
    Dictionary<LetterGroup, HashSet<char>> zipperGroups = [];
    HashSet<char> zipperLeaves = [];

    // first pass: create the trie structure
    foreach (string word in words)
    {
        LetterGroup currentGroup = startGroup;

        for (int i = 0; i < word.Length; i++)
        {
            char letter = word[i];
            bool isFinalLetter = i == word.Length - 1;

            if (isFinalLetter)
            {
                currentGroup.Leaves.Add(letter);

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
                    currentGroup.InternalLetters.Add(letter, nextGroup = new());
                    parents[nextGroup] = new()
                    {
                        {letter, new([currentGroup]) }
                    };
                }
                currentGroup = nextGroup;
            }
        }
    }

    // second pass: compress the trie structure into a DAWG
    while (zipperLeaves.Count > 0 || zipperGroups.Count > 0)
    {
        HashSet<LetterGroup> setToJoin;

        if (zipperLeaves.Count > 0)
        {
            char leaf = zipperLeaves.First();
            zipperLeaves.Remove(leaf);

            setToJoin = leafParents[leaf];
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

            setToJoin = parents[groupEntry.Key][node];
        }

        JoinGroupSet(setToJoin);
    }

    Console.WriteLine();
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
                }

                node2 = node2.Next;
            }

            node1 = node1.Next;
        }
    }

    LetterGroup? JoinGroups(LetterGroup group1, LetterGroup group2)
    {
        group1 = group1.Tail;
        group2 = group2.Tail;

        if (group1 == group2)
        {
            return group1;
        }

        Queue<(LetterGroup, (LetterGroup?, LetterGroup?))>? newChain = null;
        Dictionary<LetterGroup, LetterGroup>? replacements = null;
        LetterGroup? iterator1 = group1;
        LetterGroup? iterator2 = group2;
        LetterGroup? bigGroup1 = group1;
        LetterGroup? bigGroup2 = group2;
        while (iterator1 != null || iterator2 != null)
        {
            if (iterator1 != null && iterator2 != null)
            {
                GroupComparison? comparison = GetGroupComparison(iterator1, iterator2);

                if (comparison == null)
                {
                    return null;
                }

                replacements ??= [];
                newChain ??= [];

                comparison.Deconstruct(out LetterGroup intersection, out LetterGroup difference, out bool reversed);

                LetterGroup? difference1;
                LetterGroup? difference2;
                if (reversed)
                {
                    difference2 = difference;
                    difference1 = null;
                }
                else
                {
                    difference1 = difference;
                    difference2 = null;
                }

                int diff1Count = GetGroupLength(difference1);
                int diff2Count = GetGroupLength(difference2);

                if (diff1Count > 0)
                {
                    newChain.Enqueue((intersection, (null, bigGroup2)));
                    replacements[bigGroup2!] = intersection;

                    iterator1 = difference1;
                    iterator2 = bigGroup2!.PreviousEntry;
                    bigGroup2 = iterator2;
                }
                else
                {
                    if (diff2Count > 0)
                    {
                        newChain.Enqueue((intersection, (bigGroup1, null)));
                        replacements[bigGroup1!] = intersection;

                        iterator1 = bigGroup1!.PreviousEntry;
                        bigGroup1 = iterator1;
                        iterator2 = difference2;
                    }
                    else
                    {
                        newChain.Enqueue((intersection, (bigGroup1, bigGroup2)));
                        replacements[bigGroup1!] = intersection;
                        replacements[bigGroup2!] = intersection;

                        iterator1 = bigGroup1!.PreviousEntry;
                        bigGroup1 = iterator1;
                        iterator2 = bigGroup2!.PreviousEntry;
                        bigGroup2 = iterator2;
                    }
                }
            }
            else
            {
                LetterGroup remainingClone = GetCloneWithReplacedTargets(iterator1 ?? iterator2!);

                newChain!.Enqueue((remainingClone, (bigGroup1, bigGroup2)));
                if (bigGroup1 != null)
                {
                    replacements![bigGroup1] = remainingClone;
                    iterator1 = bigGroup1!.PreviousEntry;
                    bigGroup1 = iterator1;
                }
                if (bigGroup2 != null)
                {
                    replacements![bigGroup2] = remainingClone;
                    iterator2 = bigGroup2!.PreviousEntry;
                    bigGroup2 = iterator2;
                }
            }
        }

        LetterGroup? result = null;
        while (newChain!.Count > 0)
        {
            (LetterGroup, (LetterGroup?, LetterGroup?)) chainEntry = newChain.Dequeue();

            if (result == null)
            {
                result = chainEntry.Item1;
            }
            else
            {
                result.PreviousEntry = chainEntry.Item1;
                result = result.Head;
            }

            // set the new groups as parents of their children
            foreach (KeyValuePair<char, LetterGroup> childEntry in chainEntry.Item1.InternalLetters)
            {
                parents[childEntry.Value][childEntry.Key].Add(chainEntry.Item1);
            }
            foreach (char leaf in chainEntry.Item1.Leaves)
            {
                leafParents[leaf].Add(chainEntry.Item1);
            }

            // determine the parent and zippergroup sets for each of the new groups
            if (chainEntry.Item2.Item1 == null)
            {
                if (chainEntry.Item2.Item2 != null)
                {
                    parents[chainEntry.Item1] = parents[chainEntry.Item2.Item2];

                    if (zipperGroups.TryGetValue(chainEntry.Item2.Item2, out HashSet<char>? zipperChars))
                    {
                        zipperGroups[chainEntry.Item1] = zipperChars;
                        zipperGroups.Remove(chainEntry.Item2.Item2);
                    }
                }
            }
            else
            {
                if (chainEntry.Item2.Item2 == null)
                {
                    parents[chainEntry.Item1] = parents[chainEntry.Item2.Item1];

                    if (zipperGroups.TryGetValue(chainEntry.Item2.Item1, out HashSet<char>? zipperChars))
                    {
                        zipperGroups[chainEntry.Item1] = zipperChars;
                        zipperGroups.Remove(chainEntry.Item2.Item1);
                    }
                }
                else
                {
                    parents[chainEntry.Item1] = MergeDictionaries(parents[chainEntry.Item2.Item1], parents[chainEntry.Item2.Item2]);

                    HashSet<char>? computedZipperGroup;

                    HashSet<char> commonChars = [.. parents[chainEntry.Item2.Item1].Keys.Where(parents[chainEntry.Item2.Item2].ContainsKey)];
                    if (commonChars.Count > 0)
                    {
                        computedZipperGroup = commonChars;
                        zipperGroups[chainEntry.Item1] = computedZipperGroup;
                    }
                    else
                    {
                        computedZipperGroup = null;
                    }

                    if (zipperGroups.TryGetValue(chainEntry.Item2.Item1, out HashSet<char>? zipperChars))
                    {
                        if (computedZipperGroup == null)
                        {
                            computedZipperGroup = zipperChars;
                            zipperGroups[chainEntry.Item1] = computedZipperGroup;
                        }
                        else
                        {
                            computedZipperGroup.UnionWith(zipperChars);
                        }
                        zipperGroups.Remove(chainEntry.Item2.Item1);
                    }

                    if (zipperGroups.TryGetValue(chainEntry.Item2.Item2, out zipperChars))
                    {
                        if (computedZipperGroup == null)
                        {
                            computedZipperGroup = zipperChars;
                            zipperGroups[chainEntry.Item1] = computedZipperGroup;
                        }
                        else
                        {
                            computedZipperGroup.UnionWith(zipperChars);
                        }
                        zipperGroups.Remove(chainEntry.Item2.Item2);
                    }

                }
            }

            // remove the old groups from their sons parent lists
            foreach (LetterGroup? oldGroup in new LetterGroup?[] { chainEntry.Item2.Item1, chainEntry.Item2.Item2 })
            {
                if (oldGroup != null)
                {
                    foreach (KeyValuePair<char, LetterGroup> childEntry in oldGroup.InternalLetters)
                    {
                        if (parents.TryGetValue(childEntry.Value, out Dictionary<char, HashSet<LetterGroup>>? childParents))
                        {
                            childParents[childEntry.Key].Remove(oldGroup);
                        }
                    }
                    foreach (char leaf in oldGroup.Leaves)
                    {
                        leafParents[leaf].Remove(oldGroup);
                    }
                }
            }

            // update the parents to point to the new groups
            foreach (KeyValuePair<char, HashSet<LetterGroup>> parentsEntry in parents[chainEntry.Item1])
            {
                foreach (LetterGroup parent in parentsEntry.Value)
                {
                    parent.InternalLetters[parentsEntry.Key] = chainEntry.Item1;
                }
            }

            // remove the old groups from the parents dictionary
            if (chainEntry.Item2.Item1 != null)
            {
                parents.Remove(chainEntry.Item2.Item1);
            }
            if (chainEntry.Item2.Item2 != null)
            {
                parents.Remove(chainEntry.Item2.Item2);
            }

        }

        // there is a start group, update it in case it was removed
        if (group1.Head == startGroup)
        {
            startGroup = result!;
        }
        else
        {
            if (group2.Head == startGroup)
            {
                startGroup = result!;
            }
        }

        return result;

        LetterGroup GetCloneWithReplacedTargets(LetterGroup originalGroup)
        {
            return new(new(originalGroup.InternalLetters.ToDictionary(entry => entry.Key, entry => GetTrueTarget(entry.Value))), [.. originalGroup.Leaves]);
        }

        LetterGroup GetTrueTarget(LetterGroup originalTarget)
        {
            return replacements?.GetValueOrDefault(originalTarget, originalTarget) ?? originalTarget;
        }

        Dictionary<char, HashSet<LetterGroup>> MergeDictionaries(Dictionary<char, HashSet<LetterGroup>> dict1, Dictionary<char, HashSet<LetterGroup>> dict2)
        {
            var merged = new Dictionary<char, HashSet<LetterGroup>>(dict1);

            foreach (var (key, set) in dict2)
            {
                if (merged.TryGetValue(key, out var existingSet))
                {
                    if (existingSet.Count < set.Count)
                    {
                        set.UnionWith(existingSet);
                        merged[key] = set;
                    }
                    else
                    {
                        existingSet.UnionWith(set);
                    }
                }
                else
                {
                    merged[key] = set;
                }
            }

            return merged;
        }

        GroupComparison? GetGroupComparison(LetterGroup group1, LetterGroup group2)
        {
            if (group1 == group2)
            {
                return null;
            }

            LetterGroup swallower;
            LetterGroup swallowed;
            bool reversed;

            int leavesDifference = group1.Leaves.Count - group2.Leaves.Count;
            int internalDifference = group1.InternalLetters.Count - group2.InternalLetters.Count;

            if (internalDifference == 0)
            {
                if (leavesDifference < 0)
                {
                    swallower = group2;
                    swallowed = group1;
                    leavesDifference = -leavesDifference;
                    reversed = true;
                }
                else
                {
                    swallower = group1;
                    swallowed = group2;
                    reversed = false;
                }
            }
            else
            {
                if (internalDifference < 0)
                {
                    swallower = group2;
                    swallowed = group1;
                    internalDifference = -internalDifference;
                    leavesDifference = -leavesDifference;
                    reversed = true;
                }
                else
                {
                    swallower = group1;
                    swallowed = group2;
                    reversed = false;
                }

                if (leavesDifference < 0)
                {
                    return null;
                }
            }

            List<char>? intersectionLeaves = null;
            List<char>? differenceLeaves = null;
            List<KeyValuePair<char, LetterGroup>>? intersectionInternal = null;
            List<KeyValuePair<char, LetterGroup>>? differenceInternal = null;

            foreach (char leaf in swallower.Leaves)
            {
                if (swallowed.Leaves.Contains(leaf))
                {
                    (intersectionLeaves ??= []).Add(leaf);
                }
                else
                {
                    if (--leavesDifference < 0)
                    {
                        return null;
                    }
                    (differenceLeaves ??= []).Add(leaf);
                }
            }

            foreach (KeyValuePair<char, LetterGroup> internalEntry in swallower.InternalLetters)
            {
                if (swallowed.InternalLetters.TryGetValue(internalEntry.Key, out LetterGroup? target))
                {
                    LetterGroup trueTarget = GetTrueTarget(internalEntry.Value);
                    if (trueTarget == GetTrueTarget(target))
                    {
                        (intersectionInternal ??= []).Add(new KeyValuePair<char, LetterGroup>(internalEntry.Key, trueTarget));
                    }
                    else
                    {
                        if (--internalDifference < 0)
                        {
                            return null;
                        }
                        (differenceInternal ??= []).Add(internalEntry);
                    }
                }
                else
                {
                    if (--internalDifference < 0)
                    {
                        return null;
                    }
                    (differenceInternal ??= []).Add(internalEntry);
                }
            }

            return new(
                new((intersectionInternal ?? []).ToDictionary(entry => entry.Key, entry => entry.Value), [.. intersectionLeaves ?? []]),
                new((differenceInternal ?? []).ToDictionary(entry => entry.Key, entry => entry.Value), [.. differenceLeaves ?? []]),
                reversed
                );
        }
    }

    static int GetGroupLength(LetterGroup? group)
    {
        return group == null ? 0 : group.InternalLetters.Count + group.Leaves.Count;
    }

    static int GetChainLength(LetterGroup? group)
    {
        return group == null ? 0 : (GetGroupLength(group) + GetChainLength(group.NextEntry));
    }
}

static void ClearCurrentLine()
{
    Console.SetCursorPosition(0, Console.CursorTop);
    Console.Write(new string(' ', Console.WindowWidth - 1));
    Console.SetCursorPosition(0, Console.CursorTop);
}

static LetterGroup WordListToLetterGroupDaciuk(string[] words)
{
    ArgumentNullException.ThrowIfNull(words);

    string[] sortedWords = words
        .Where(word => word.Length > 0)
        .Distinct(StringComparer.Ordinal)
        .OrderBy(word => word, StringComparer.Ordinal)
        .ToArray();

    int nextStateId = 0;
    DaciukState root = CreateState();
    List<DaciukState> path = [root];
    Dictionary<DaciukStateSignature, DaciukState> registry = [];
    string previousWord = string.Empty;

    foreach (string word in sortedWords)
    {
        int commonPrefixLength = 0;
        int prefixLimit = Math.Min(previousWord.Length, word.Length);
        while (commonPrefixLength < prefixLimit && previousWord[commonPrefixLength] == word[commonPrefixLength])
        {
            commonPrefixLength++;
        }

        MinimizeSuffix(commonPrefixLength);

        DaciukState current = path[^1];
        for (int i = commonPrefixLength; i < word.Length; i++)
        {
            DaciukState child = CreateState();
            current.Transitions.Add(word[i], child);
            path.Add(child);
            current = child;
        }

        current.IsFinal = true;
        previousWord = word;
    }

    MinimizeSuffix(0);

    HashSet<DaciukState> visited = [];
    Stack<DaciukState> pending = new();
    List<DaciukState> states = [];
    pending.Push(root);
    while (pending.TryPop(out DaciukState? state))
    {
        if (!visited.Add(state))
        {
            continue;
        }

        states.Add(state);
        foreach (DaciukState target in state.Transitions.Values)
        {
            pending.Push(target);
        }
    }

    Dictionary<DaciukState, LetterGroup> groups = states.ToDictionary(state => state, _ => new LetterGroup());
    foreach (DaciukState state in states)
    {
        LetterGroup group = groups[state];
        foreach (KeyValuePair<char, DaciukState> transition in state.Transitions)
        {
            if (transition.Value.IsFinal)
            {
                group.Leaves.Add(transition.Key);
            }

            if (transition.Value.Transitions.Count > 0)
            {
                group.InternalLetters.Add(transition.Key, groups[transition.Value]);
            }
        }
    }

    return groups[root];

    DaciukState CreateState() => new(nextStateId++);

    void MinimizeSuffix(int commonPrefixLength)
    {
        for (int depth = previousWord.Length; depth > commonPrefixLength; depth--)
        {
            DaciukState parent = path[depth - 1];
            char letter = previousWord[depth - 1];
            DaciukState state = path[depth];
            DaciukStateSignature signature = new(
                state.IsFinal,
                state.Transitions
                    .OrderBy(transition => transition.Key)
                    .Select(transition => new DaciukTransition(transition.Key, transition.Value.Id))
                    .ToArray());

            if (registry.TryGetValue(signature, out DaciukState? equivalent))
            {
                parent.Transitions[letter] = equivalent;
            }
            else
            {
                registry.Add(signature, state);
            }

            path.RemoveAt(depth);
        }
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

if (args.Length > 0 && args[0] == "--compare")
{
    if (args.Length != 2)
    {
        Console.WriteLine("Usage: DAWGCompressor.exe --compare [input file]");
        return 1;
    }

    string[] comparisonWords = File.ReadAllLines(args[1]);

    System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
    LetterGroup existingStructure = WordListToLetterGroup(comparisonWords);
    stopwatch.Stop();
    TimeSpan existingBuildTime = stopwatch.Elapsed;

    stopwatch.Restart();
    LetterGroup daciukStructure = WordListToLetterGroupDaciuk(comparisonWords);
    stopwatch.Stop();
    TimeSpan daciukBuildTime = stopwatch.Elapsed;

    byte[] existingBytes = SerializeLetterGroup(existingStructure);
    byte[] daciukBytes = SerializeLetterGroup(daciukStructure);

    Console.WriteLine($"Existing builder: {existingBuildTime.TotalSeconds:F3} seconds, {existingBytes.Length} bytes");
    Console.WriteLine($"Daciuk builder: {daciukBuildTime.TotalSeconds:F3} seconds, {daciukBytes.Length} bytes");
    Console.WriteLine($"Size difference (Daciuk - existing): {daciukBytes.Length - existingBytes.Length} bytes");
    return 0;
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

sealed class DaciukState(int id)
{
    internal int Id { get; } = id;
    internal bool IsFinal { get; set; }
    internal Dictionary<char, DaciukState> Transitions { get; } = [];
}

readonly record struct DaciukTransition(char Letter, int TargetId);

sealed class DaciukStateSignature(bool isFinal, DaciukTransition[] transitions) : IEquatable<DaciukStateSignature>
{
    private readonly bool isFinal = isFinal;
    private readonly DaciukTransition[] transitions = transitions;

    public bool Equals(DaciukStateSignature? other)
    {
        return other is not null
            && isFinal == other.isFinal
            && transitions.AsSpan().SequenceEqual(other.transitions);
    }

    public override bool Equals(object? obj) => obj is DaciukStateSignature other && Equals(other);

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(isFinal);
        foreach (DaciukTransition transition in transitions)
        {
            hash.Add(transition.Letter);
            hash.Add(transition.TargetId);
        }
        return hash.ToHashCode();
    }
}
