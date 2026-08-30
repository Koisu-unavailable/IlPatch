using ILPatch.Diff;
using ILPatch.IL;

namespace ILPatch.Tests;

public sealed class ILDiffEngineTests
{
    private readonly ILDiffEngine _engine = new();

    [Fact]
    public void IdenticalSequencesNeedNoOperations()
    {
        var instructions = Sequence("A", "B", "C");

        var patch = _engine.Diff(instructions, instructions);

        Assert.Empty(patch.Operations);
    }

    [Fact]
    public void InsertUsesTheFollowingOriginalInstructionAsAnchor()
    {
        var patch = _engine.Diff(Sequence("A", "B", "C"), Sequence("A", "X", "B", "C"));

        var operation = Assert.IsType<InsertOperation>(Assert.Single(patch.Operations));
        Assert.Equal(1, operation.AnchorIndex);
        Assert.Equal("old-1", operation.AnchorLabel);
        Assert.Equal("X", operation.Instruction.OpCode);
    }

    [Fact]
    public void DeleteRemovesTheOldInstruction()
    {
        var patch = _engine.Diff(Sequence("A", "X", "B", "C"), Sequence("A", "B", "C"));

        var operation = Assert.IsType<DeleteOperation>(Assert.Single(patch.Operations));
        Assert.Equal("X", operation.Instruction.OpCode);
        Assert.Equal(1, operation.Instruction.Index);
    }

    [Fact]
    public void ReplacementIsRepresentedAsDeleteAndInsert()
    {
        var patch = _engine.Diff(Sequence("A", "B", "C"), Sequence("A", "X", "C"));

        Assert.Collection(
            patch.Operations,
            operation => Assert.Equal("B", Assert.IsType<DeleteOperation>(operation).Instruction.OpCode),
            operation => Assert.Equal("X", Assert.IsType<InsertOperation>(operation).Instruction.OpCode));
    }

    [Fact]
    public void RepeatedInstructionsHaveDeterministicLeftBiasedAlignment()
    {
        var patch = _engine.Diff(Sequence("A", "A", "B"), Sequence("A", "B"));

        var operation = Assert.IsType<DeleteOperation>(Assert.Single(patch.Operations));
        Assert.Equal(1, operation.Instruction.Index);
    }

    [Fact]
    public void BranchesRemainMatchedWhenTheirLabelsMoveButTargetsStayAligned()
    {
        var oldInstructions = new[]
        {
            new ILInstruction("old-0", 0, "br", new BranchOperand("old-2")),
            new ILInstruction("old-1", 1, "nop"),
            new ILInstruction("old-2", 2, "ret")
        };
        var newInstructions = new[]
        {
            new ILInstruction("new-0", 0, "br", new BranchOperand("new-3")),
            new ILInstruction("new-1", 1, "nop"),
            new ILInstruction("new-2", 2, "nop"),
            new ILInstruction("new-3", 3, "ret")
        };

        var patch = _engine.Diff(oldInstructions, newInstructions);

        var insert = Assert.IsType<InsertOperation>(Assert.Single(patch.Operations));
        Assert.Equal("nop", insert.Instruction.OpCode);
        Assert.Equal(2, insert.AnchorIndex);
        Assert.Equal(2, patch.OriginalIndexByNewLabel["new-3"]);
    }

    private static IReadOnlyList<ILInstruction> Sequence(params string[] opcodes) => opcodes
        .Select((opcode, index) => new ILInstruction($"old-{index}", index, opcode))
        .ToArray();
}
