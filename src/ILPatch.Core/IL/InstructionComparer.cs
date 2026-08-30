namespace ILPatch.IL;

public interface IInstructionComparer
{
    bool Equals(ILInstruction left, ILInstruction right);
}

/// <summary>
/// Compares instructions by opcode and normalized operand values. It never relies
/// on object identity from a particular assembly reader.
/// </summary>
public sealed class InstructionComparer : IInstructionComparer
{
    public bool Equals(ILInstruction left, ILInstruction right) =>
        string.Equals(left.OpCode, right.OpCode, StringComparison.Ordinal) &&
        Equals(left.Operand, right.Operand);

    /// <summary>
    /// Used by the sequence alignment pass. A branch destination is checked after
    /// the surrounding instructions have been aligned, which avoids treating an
    /// unchanged branch as different merely because byte offsets moved.
    /// </summary>
    public bool EqualsIgnoringBranchTargets(ILInstruction left, ILInstruction right) =>
        string.Equals(left.OpCode, right.OpCode, StringComparison.Ordinal) &&
        (left.Operand, right.Operand) switch
        {
            (BranchOperand, BranchOperand) => true,
            (SwitchOperand, SwitchOperand) => true,
            _ => Equals(left.Operand, right.Operand)
        };
}
