using ILPatch.IL;

namespace ILPatch.Tests;

public sealed class InstructionComparerTests
{
    private readonly InstructionComparer _comparer = new();

    [Fact]
    public void SameOpcodeAndIntegerOperandAreEqual()
    {
        Assert.True(_comparer.Equals(Instruction("ldc.i4", new IntegerOperand(10)), Instruction("ldc.i4", new IntegerOperand(10))));
    }

    [Fact]
    public void DifferentOpcodeOrOperandAreNotEqual()
    {
        Assert.False(_comparer.Equals(Instruction("ldc.i4", new IntegerOperand(10)), Instruction("ldc.i8", new IntegerOperand(10))));
        Assert.False(_comparer.Equals(Instruction("ldstr", new StringOperand("old")), Instruction("ldstr", new StringOperand("new"))));
    }

    [Fact]
    public void LogicalMembersAndLocalsCompareByValue()
    {
        var declaringType = new TypeOperand("Example.Widget", "Example");
        var method = new MethodOperand(declaringType, "Run", [new TypeOperand("System.Int32", "System.Runtime")]);
        var field = new FieldOperand(declaringType, "Count");

        Assert.True(_comparer.Equals(Instruction("call", method), Instruction("call", method with { })));
        Assert.True(_comparer.Equals(Instruction("ldfld", field), Instruction("ldfld", field with { })));
        Assert.True(_comparer.Equals(Instruction("ldloc", new LocalOperand(2)), Instruction("ldloc", new LocalOperand(2))));
        Assert.True(_comparer.Equals(Instruction("ldarg", new ArgumentOperand(1)), Instruction("ldarg", new ArgumentOperand(1))));
    }

    [Fact]
    public void BranchesCompareByTargetLabel()
    {
        Assert.True(_comparer.Equals(Instruction("br", new BranchOperand("IL_0010")), Instruction("br", new BranchOperand("IL_0010"))));
        Assert.False(_comparer.Equals(Instruction("br", new BranchOperand("IL_0010")), Instruction("br", new BranchOperand("IL_0011"))));
    }

    private static ILInstruction Instruction(string opcode, ILOperand? operand = null) => new("IL_0000", 0, opcode, operand);
}
