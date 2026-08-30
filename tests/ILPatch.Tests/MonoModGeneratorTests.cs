using ILPatch.Diff;
using ILPatch.Generation;
using ILPatch.IL;

namespace ILPatch.Tests;

public sealed class MonoModGeneratorTests
{
    [Fact]
    public void EmitsIntegerInsertionAndDeletion()
    {
        var deleted = new ILInstruction("IL_0001", 1, "ldc.i4.1");
        var inserted = new ILInstruction("IL_0002", 2, "ldc.i4", new IntegerOperand(10));
        var patch = new ILPatch.Diff.ILPatch(
            [new DeleteOperation(deleted), new InsertOperation(2, "IL_0002", inserted)]);

        var source = new MonoModGenerator().Generate(patch);

        Assert.Contains("cursor.Goto(2);", source);
        Assert.Contains("cursor.Emit(OpCodes.Ldc_I4, (int)10);", source);
        Assert.Contains("cursor.Remove();", source);
    }

    [Fact]
    public void EmitsLabelsForInsertedBranches()
    {
        var branch = new ILInstruction("new-0", 0, "br", new BranchOperand("new-1"));
        var target = new ILInstruction("new-1", 1, "ret");
        var patch = new ILPatch.Diff.ILPatch(
            [new InsertOperation(0, "old-0", branch), new InsertOperation(0, "old-0", target)]);

        var source = new MonoModGenerator().Generate(patch);

        Assert.Contains("var target_new_1 = cursor.DefineLabel();", source);
        Assert.Contains("EmitBranch(cursor, OpCodes.Br, target_new_1);", source);
        Assert.Contains("cursor.MarkLabel(target_new_1);", source);
    }

    [Fact]
    public void EmitsReflectionBasedMemberOperands()
    {
        var method = new MethodOperand(
            new TypeOperand("System.Math", "System.Runtime"),
            "Abs",
            [new TypeOperand("System.Int32", "System.Runtime")]);
        var patch = new ILPatch.Diff.ILPatch(
            [new InsertOperation(0, "old-0", new ILInstruction("new-0", 0, "call", method))]);

        var source = new MonoModGenerator().Generate(patch);

        Assert.Contains("ResolveMethod(", source);
        Assert.Contains("\"Abs\"", source);
        Assert.Contains("ResolveType", source);
    }
}
