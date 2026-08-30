namespace ILPatch.IL;

/// <summary>
/// A library-independent representation of one instruction in a method body.
/// Labels identify the source instruction; indices are used only as stable anchors
/// while generating a patch for that exact original method.
/// </summary>
public sealed record ILInstruction(string Label, int Index, string OpCode, ILOperand? Operand = null)
{
    public override string ToString() => Operand is null
        ? $"{Label}: {OpCode}"
        : $"{Label}: {OpCode} {Operand}";
}

public abstract record ILOperand;

public sealed record IntegerOperand(long Value) : ILOperand
{
    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

public sealed record FloatingPointOperand(double Value, bool IsSinglePrecision) : ILOperand
{
    public override string ToString() => Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed record StringOperand(string Value) : ILOperand
{
    public override string ToString() => $"\"{Value}\"";
}

public sealed record TypeOperand(string FullName, string AssemblyName) : ILOperand
{
    public string AssemblyQualifiedName => $"{FullName}, {AssemblyName}";
    public override string ToString() => FullName;
}

public sealed record MethodOperand(
    TypeOperand DeclaringType,
    string Name,
    IReadOnlyList<TypeOperand> ParameterTypes,
    int GenericArity = 0) : ILOperand
{
    public override string ToString() =>
        $"{DeclaringType.FullName}::{Name}({string.Join(", ", ParameterTypes.Select(type => type.FullName))})";
}

public sealed record FieldOperand(TypeOperand DeclaringType, string Name) : ILOperand
{
    public override string ToString() => $"{DeclaringType.FullName}::{Name}";
}

public sealed record LocalOperand(int Index) : ILOperand
{
    public override string ToString() => $"V_{Index}";
}

public sealed record ArgumentOperand(int Index) : ILOperand
{
    public override string ToString() => $"A_{Index}";
}

/// <summary>
/// A branch references an instruction label rather than an IL byte offset.
/// </summary>
public sealed record BranchOperand(string TargetLabel) : ILOperand
{
    public override string ToString() => TargetLabel;
}

public sealed record SwitchOperand(IReadOnlyList<string> TargetLabels) : ILOperand
{
    public override string ToString() => string.Join(", ", TargetLabels);
}

public sealed record CallSiteOperand(string Signature) : ILOperand
{
    public override string ToString() => Signature;
}
