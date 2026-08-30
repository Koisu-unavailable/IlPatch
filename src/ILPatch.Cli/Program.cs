using ILPatch.Diff;
using ILPatch.Generation;
using ILPatch.IL;

return await RunAsync(args);

static Task<int> RunAsync(string[] arguments)
{
    try
    {
        var options = CommandLineOptions.Parse(arguments);
        var loader = new MethodLoader();
        var oldMethod = loader.LoadMethod(options.OldAssemblyPath, options.MethodName);
        var newMethod = loader.LoadMethod(options.NewAssemblyPath, options.MethodName);
        var patch = new ILDiffEngine().Diff(oldMethod.Instructions, newMethod.Instructions);
        var source = new MonoModGenerator().Generate(patch);

        if (options.OutputPath is null)
        {
            Console.Write(source);
        }
        else
        {
            File.WriteAllText(options.OutputPath, source);
            Console.Error.WriteLine($"Generated {patch.Operations.Count} operation(s) in '{Path.GetFullPath(options.OutputPath)}'.");
        }

        return Task.FromResult(0);
    }
    catch (CommandLineException exception)
    {
        Console.Error.WriteLine($"Error: {exception.Message}");
        Console.Error.WriteLine();
        Console.Error.WriteLine(CommandLineOptions.Usage);
        return Task.FromResult(2);
    }
    catch (Exception exception) when (
        exception is MethodLoadException or
        FileNotFoundException or
        UnsupportedOperandException or
        PatchGenerationException)
    {
        Console.Error.WriteLine($"Error: {exception.Message}");
        return Task.FromResult(1);
    }
}

internal sealed record CommandLineOptions(string OldAssemblyPath, string NewAssemblyPath, string MethodName, string? OutputPath)
{
    public const string Usage = "Usage: ilpatch <old-assembly> <new-assembly> --method <Namespace.Type.Method> [--output <file>]";

    public static CommandLineOptions Parse(IReadOnlyList<string> arguments)
    {
        if (arguments.Count is 1 && (arguments[0] is "--help" or "-h"))
            throw new CommandLineException("Help requested.");

        if (arguments.Count < 4)
            throw new CommandLineException("Both assembly paths and --method are required.");

        var positional = new List<string>();
        string? method = null;
        string? output = null;

        for (var index = 0; index < arguments.Count; index++)
        {
            switch (arguments[index])
            {
                case "--method" or "-m":
                    method = ReadValue(arguments, ref index, "--method");
                    break;
                case "--output" or "-o":
                    output = ReadValue(arguments, ref index, "--output");
                    break;
                case var value when value.StartsWith("-", StringComparison.Ordinal):
                    throw new CommandLineException($"Unknown option '{arguments[index]}'.");
                default:
                    positional.Add(arguments[index]);
                    break;
            }
        }

        if (positional.Count != 2)
            throw new CommandLineException("Exactly two assembly paths are required.");
        if (string.IsNullOrWhiteSpace(method))
            throw new CommandLineException("--method (or -m) is required.");

        return new CommandLineOptions(positional[0], positional[1], method, output);
    }

    private static string ReadValue(IReadOnlyList<string> arguments, ref int index, string option)
    {
        if (++index >= arguments.Count || arguments[index].StartsWith("-", StringComparison.Ordinal))
            throw new CommandLineException($"Option '{option}' requires a value.");

        return arguments[index];
    }
}

internal sealed class CommandLineException(string message) : Exception(message);
