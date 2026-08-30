using ILPatch.IL;

namespace ILPatch.Diff;

public abstract record PatchOperation;

/// <summary>
/// Inserts an instruction before <see cref="AnchorIndex"/> in the original method.
/// An anchor equal to the original instruction count means append.
/// </summary>
public sealed record InsertOperation(
    int AnchorIndex,
    string? AnchorLabel,
    ILInstruction Instruction) : PatchOperation;

/// <summary>
/// Removes this exact instruction from the original method.
/// </summary>
public sealed record DeleteOperation(ILInstruction Instruction) : PatchOperation;
