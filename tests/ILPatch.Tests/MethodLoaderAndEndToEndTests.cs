using ILPatch.Diff;
using ILPatch.Generation;
using ILPatch.IL;

namespace ILPatch.Tests;

public sealed class MethodLoaderAndEndToEndTests
{
    [Fact]
    public void LoadsMethodIntoInternalInstructions()
    {
        var method = new MethodLoader().LoadMethod(OldAssemblyPath, "ILPatch.Fixtures.Calculator.AddOne");

        Assert.NotEmpty(method.Instructions);
        Assert.Contains(method.Instructions, instruction => instruction.OpCode.StartsWith("ldc.i4", StringComparison.Ordinal));
        Assert.Equal(Enumerable.Range(0, method.Instructions.Count), method.Instructions.Select(instruction => instruction.Index));
    }

    [Fact]
    public void ReportsMissingAssemblyAndAmbiguousMethodClearly()
    {
        var loader = new MethodLoader();

        Assert.Throws<FileNotFoundException>(() => loader.LoadMethod("missing.dll", "Anything.Method"));
        var exception = Assert.Throws<MethodLoadException>(() => loader.LoadMethod(OldAssemblyPath, "ILPatch.Fixtures.Calculator.Overload"));
        Assert.Contains("ambiguous", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CompletePipelineGeneratesTheConstantChange()
    {
        var loader = new MethodLoader();
        var oldMethod = loader.LoadMethod(OldAssemblyPath, "ILPatch.Fixtures.Calculator.AddOne");
        var newMethod = loader.LoadMethod(NewAssemblyPath, "ILPatch.Fixtures.Calculator.AddOne");

        var patch = new ILDiffEngine().Diff(oldMethod.Instructions, newMethod.Instructions);
        var source = new MonoModGenerator().Generate(patch);

        Assert.NotEmpty(patch.Operations);
        Assert.Contains("OpCodes.Ldc_I4_2", source);
        Assert.Contains("cursor.Remove();", source);
    }

    private static string OldAssemblyPath => FixtureAssemblyPath("ILPatch.FixtureOld");
    private static string NewAssemblyPath => FixtureAssemblyPath("ILPatch.FixtureNew");

    private static string FixtureAssemblyPath(string projectName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ILPatch.sln")))
            directory = directory.Parent;

        if (directory is null)
            throw new InvalidOperationException("Could not locate the ILPatch solution root.");

        return Path.Combine(directory.FullName, "tests", projectName, "bin", "Debug", "net8.0", $"{projectName}.dll");
    }
}
