using ILPatch.IL;

namespace ILPatch.Diff;

/// <summary>
/// Builds a deterministic edit script using an LCS alignment. Branches are
/// aligned by opcode first, then their target relationships are verified against
/// the alignment, so byte-offset changes alone do not create false changes.
/// </summary>
public sealed class ILDiffEngine
{
    private readonly IInstructionComparer _comparer;

    public ILDiffEngine(IInstructionComparer? comparer = null)
    {
        _comparer = comparer ?? new InstructionComparer();
    }

    public ILPatch Diff(
        IReadOnlyList<ILInstruction> oldInstructions,
        IReadOnlyList<ILInstruction> newInstructions)
    {
        ArgumentNullException.ThrowIfNull(oldInstructions);
        ArgumentNullException.ThrowIfNull(newInstructions);

        var alignment = BuildAlignment(oldInstructions, newInstructions);
        var newIndexByOldIndex = alignment.ToDictionary(pair => pair.OldIndex, pair => pair.NewIndex);
        var compatibleMatches = alignment
            .Where(pair => IsCompatibleMatch(
                oldInstructions[pair.OldIndex],
                newInstructions[pair.NewIndex],
                oldInstructions,
                newInstructions,
                newIndexByOldIndex))
            .ToDictionary(pair => pair.OldIndex, pair => pair.NewIndex);

        var matchedOldIndices = compatibleMatches.Keys.ToHashSet();
        var matchedNewIndices = compatibleMatches.Values.ToHashSet();
        var operations = new List<PatchOperation>();

        var oldIndex = 0;
        var newIndex = 0;
        while (oldIndex < oldInstructions.Count || newIndex < newInstructions.Count)
        {
            if (oldIndex < oldInstructions.Count &&
                newIndex < newInstructions.Count &&
                compatibleMatches.TryGetValue(oldIndex, out var matchedNewIndex) &&
                matchedNewIndex == newIndex)
            {
                oldIndex++;
                newIndex++;
                continue;
            }

            if (oldIndex < oldInstructions.Count && !matchedOldIndices.Contains(oldIndex))
            {
                operations.Add(new DeleteOperation(oldInstructions[oldIndex]));
                oldIndex++;
                continue;
            }

            if (newIndex < newInstructions.Count && !matchedNewIndices.Contains(newIndex))
            {
                operations.Add(new InsertOperation(
                    oldIndex,
                    oldIndex < oldInstructions.Count ? oldInstructions[oldIndex].Label : null,
                    newInstructions[newIndex]));
                newIndex++;
                continue;
            }

            // A compatible match cannot be reached until one of the unmatched
            // sequences above has been consumed. This protects callers from a
            // malformed custom comparer without producing a silent bad patch.
            throw new InvalidOperationException("Unable to construct a consistent IL edit script.");
        }

        var mapping = compatibleMatches.ToDictionary(
            pair => newInstructions[pair.Value].Label,
            pair => oldInstructions[pair.Key].Index,
            StringComparer.Ordinal);

        return new ILPatch(operations, mapping);
    }

    private List<AlignmentPair> BuildAlignment(
        IReadOnlyList<ILInstruction> oldInstructions,
        IReadOnlyList<ILInstruction> newInstructions)
    {
        var oldCount = oldInstructions.Count;
        var newCount = newInstructions.Count;
        var lengths = new int[oldCount + 1, newCount + 1];

        for (var oldIndex = oldCount - 1; oldIndex >= 0; oldIndex--)
        {
            for (var newIndex = newCount - 1; newIndex >= 0; newIndex--)
            {
                lengths[oldIndex, newIndex] = EqualsIgnoringBranchTargets(
                    oldInstructions[oldIndex], newInstructions[newIndex])
                    ? lengths[oldIndex + 1, newIndex + 1] + 1
                    : Math.Max(lengths[oldIndex + 1, newIndex], lengths[oldIndex, newIndex + 1]);
            }
        }

        var alignment = new List<AlignmentPair>();
        var oldCursor = 0;
        var newCursor = 0;
        while (oldCursor < oldCount && newCursor < newCount)
        {
            if (EqualsIgnoringBranchTargets(oldInstructions[oldCursor], newInstructions[newCursor]))
            {
                alignment.Add(new AlignmentPair(oldCursor, newCursor));
                oldCursor++;
                newCursor++;
            }
            else if (lengths[oldCursor + 1, newCursor] >= lengths[oldCursor, newCursor + 1])
            {
                // Deletion wins ties. This produces a deterministic, left-biased
                // alignment for repeated instructions.
                oldCursor++;
            }
            else
            {
                newCursor++;
            }
        }

        return alignment;
    }

    private bool IsCompatibleMatch(
        ILInstruction oldInstruction,
        ILInstruction newInstruction,
        IReadOnlyList<ILInstruction> oldInstructions,
        IReadOnlyList<ILInstruction> newInstructions,
        IReadOnlyDictionary<int, int> newIndexByOldIndex)
    {
        if (!EqualsIgnoringBranchTargets(oldInstruction, newInstruction))
            return false;

        return (oldInstruction.Operand, newInstruction.Operand) switch
        {
            (BranchOperand oldBranch, BranchOperand newBranch) => TargetsMatch(
                oldBranch.TargetLabel,
                newBranch.TargetLabel,
                oldInstructions,
                newInstructions,
                newIndexByOldIndex),
            (SwitchOperand oldSwitch, SwitchOperand newSwitch) =>
                oldSwitch.TargetLabels.Count == newSwitch.TargetLabels.Count &&
                oldSwitch.TargetLabels.Zip(newSwitch.TargetLabels).All(pair => TargetsMatch(
                    pair.First,
                    pair.Second,
                    oldInstructions,
                    newInstructions,
                    newIndexByOldIndex)),
            _ => _comparer.Equals(oldInstruction, newInstruction)
        };
    }

    private static bool TargetsMatch(
        string oldLabel,
        string newLabel,
        IReadOnlyList<ILInstruction> oldInstructions,
        IReadOnlyList<ILInstruction> newInstructions,
        IReadOnlyDictionary<int, int> newIndexByOldIndex)
    {
        var oldTargetIndex = FindIndexByLabel(oldInstructions, oldLabel);
        var newTargetIndex = FindIndexByLabel(newInstructions, newLabel);

        return oldTargetIndex >= 0 &&
            newTargetIndex >= 0 &&
            newIndexByOldIndex.TryGetValue(oldTargetIndex, out var mappedNewIndex) &&
            mappedNewIndex == newTargetIndex;
    }

    private static int FindIndexByLabel(IReadOnlyList<ILInstruction> instructions, string label)
    {
        for (var index = 0; index < instructions.Count; index++)
        {
            if (string.Equals(instructions[index].Label, label, StringComparison.Ordinal))
                return index;
        }

        return -1;
    }

    private bool EqualsIgnoringBranchTargets(ILInstruction left, ILInstruction right) =>
        string.Equals(left.OpCode, right.OpCode, StringComparison.Ordinal) &&
        (left.Operand, right.Operand) switch
        {
            (BranchOperand, BranchOperand) => true,
            (SwitchOperand, SwitchOperand) => true,
            _ => _comparer.Equals(left, right)
        };

    private sealed record AlignmentPair(int OldIndex, int NewIndex);
}
