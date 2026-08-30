using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ILPatch.IL;

public sealed record LoadedMethod(
    string AssemblyPath,
    string TypeName,
    string MethodName,
    IReadOnlyList<ILInstruction> Instructions);

public sealed class MethodLoader
{
    public LoadedMethod LoadMethod(string assemblyPath, string fullyQualifiedMethodName)
    {
        if (string.IsNullOrWhiteSpace(assemblyPath))
            throw new ArgumentException("An assembly path is required.", nameof(assemblyPath));

        if (!File.Exists(assemblyPath))
            throw new FileNotFoundException($"Assembly not found: '{assemblyPath}'.", assemblyPath);

        var (typeName, methodName) = SplitMethodName(fullyQualifiedMethodName);

        try
        {
            using var assembly = AssemblyDefinition.ReadAssembly(
                assemblyPath,
                new ReaderParameters { ReadingMode = ReadingMode.Immediate, InMemory = true });

            var type = assembly.MainModule
                .GetTypes()
                .SingleOrDefault(candidate => MatchesTypeName(candidate, typeName));

            if (type is null)
                throw new MethodLoadException(
                    $"Type '{typeName}' was not found in assembly '{assemblyPath}'.");

            var methods = type.Methods
                .Where(candidate => string.Equals(candidate.Name, methodName, StringComparison.Ordinal))
                .ToArray();

            if (methods.Length == 0)
                throw new MethodLoadException(
                    $"Method '{fullyQualifiedMethodName}' was not found in assembly '{assemblyPath}'.");

            if (methods.Length > 1)
                throw new MethodLoadException(
                    $"Method '{fullyQualifiedMethodName}' is ambiguous in assembly '{assemblyPath}'. " +
                    "Specify a method name that is not overloaded.");

            var method = methods[0];
            if (!method.HasBody)
                throw new MethodLoadException(
                    $"Method '{fullyQualifiedMethodName}' in assembly '{assemblyPath}' has no IL body.");

            return new LoadedMethod(
                Path.GetFullPath(assemblyPath),
                type.FullName,
                method.FullName,
                ConvertInstructions(method));
        }
        catch (MethodLoadException)
        {
            throw;
        }
        catch (BadImageFormatException exception)
        {
            throw new MethodLoadException($"Invalid .NET assembly '{assemblyPath}'.", exception);
        }
        catch (IOException exception)
        {
            throw new MethodLoadException($"Unable to read assembly '{assemblyPath}'.", exception);
        }
    }

    private static (string TypeName, string MethodName) SplitMethodName(string fullyQualifiedMethodName)
    {
        if (string.IsNullOrWhiteSpace(fullyQualifiedMethodName))
            throw new ArgumentException("A fully qualified method name is required.", nameof(fullyQualifiedMethodName));

        var separator = fullyQualifiedMethodName.LastIndexOf(".", StringComparison.Ordinal);
        if (separator <= 0 || separator == fullyQualifiedMethodName.Length - 1)
            throw new ArgumentException(
                $"Method '{fullyQualifiedMethodName}' must use the form 'Namespace.Type.Method'.",
                nameof(fullyQualifiedMethodName));

        return (fullyQualifiedMethodName[..separator], fullyQualifiedMethodName[(separator + 1)..]);
    }

    private static bool MatchesTypeName(TypeDefinition type, string requestedName) =>
        string.Equals(type.FullName, requestedName, StringComparison.Ordinal) ||
        string.Equals(type.FullName.Replace('/', '.'), requestedName, StringComparison.Ordinal);

    private static IReadOnlyList<ILInstruction> ConvertInstructions(MethodDefinition method)
    {
        var instructions = method.Body.Instructions;
        var labels = instructions.ToDictionary(
            instruction => instruction,
            instruction => CreateLabel(instruction.Offset));

        return instructions
            .Select((instruction, index) => new ILInstruction(
                labels[instruction],
                index,
                instruction.OpCode.Name,
                ConvertOperand(instruction.Operand, labels)))
            .ToArray();
    }

    private static string CreateLabel(int offset) => $"IL_{offset:X4}";

    private static ILOperand? ConvertOperand(
        object? operand,
        IReadOnlyDictionary<Instruction, string> labels) => operand switch
    {
        null => null,
        sbyte value => new IntegerOperand(value),
        byte value => new IntegerOperand(value),
        short value => new IntegerOperand(value),
        ushort value => new IntegerOperand(value),
        int value => new IntegerOperand(value),
        uint value => new IntegerOperand(value),
        long value => new IntegerOperand(value),
        ulong value when value <= long.MaxValue => new IntegerOperand((long)value),
        float value => new FloatingPointOperand(value, IsSinglePrecision: true),
        double value => new FloatingPointOperand(value, IsSinglePrecision: false),
        string value => new StringOperand(value),
        TypeReference value => ToTypeOperand(value),
        MethodReference value => new MethodOperand(
            ToTypeOperand(value.DeclaringType),
            value.Name,
            value.Parameters.Select(parameter => ToTypeOperand(parameter.ParameterType)).ToArray(),
            value.GenericParameters.Count),
        FieldReference value => new FieldOperand(ToTypeOperand(value.DeclaringType), value.Name),
        VariableDefinition value => new LocalOperand(value.Index),
        ParameterDefinition value => new ArgumentOperand(value.Index),
        Instruction value => new BranchOperand(labels[value]),
        Instruction[] value => new SwitchOperand(value.Select(target => labels[target]).ToArray()),
        CallSite value => new CallSiteOperand(value.FullName),
        _ => throw new UnsupportedOperandException(
            $"Unsupported IL operand type '{operand.GetType().FullName}'.")
    };

    private static TypeOperand ToTypeOperand(TypeReference type) => new(
        type.FullName.Replace('/', '+'),
        GetAssemblyName(type));

    private static string GetAssemblyName(TypeReference type) => type.Scope switch
    {
        AssemblyNameReference reference => reference.Name,
        ModuleDefinition module => module.Assembly.Name.Name,
        ModuleReference reference => reference.Name,
        _ => type.Module.Assembly.Name.Name
    };
}

public sealed class MethodLoadException : Exception
{
    public MethodLoadException(string message) : base(message) { }
    public MethodLoadException(string message, Exception innerException) : base(message, innerException) { }
}

public sealed class UnsupportedOperandException : Exception
{
    public UnsupportedOperandException(string message) : base(message) { }
}
