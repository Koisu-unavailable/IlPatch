using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Text.Json;
using ILPatch.Diff;
using ILPatch.IL;

namespace ILPatch.Generation;

/// <summary>
/// Produces a standalone MonoMod IL hook. The generated hook captures labels for
/// retained targets and creates labels for inserted targets, never using IL byte
/// offsets as branch destinations.
/// </summary>
public sealed class MonoModGenerator
{
    private static readonly IReadOnlyDictionary<string, string> OpCodeFields =
        typeof(OpCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(OpCode))
            .Select(field => ((OpCode)field.GetValue(null)!, field.Name))
            .ToDictionary(pair => pair.Item1.Name!, pair => pair.Name, StringComparer.Ordinal);

    public string Generate(ILPatch.Diff.ILPatch patch)
    {
        ArgumentNullException.ThrowIfNull(patch);

        var inserts = patch.Operations.OfType<InsertOperation>().ToArray();
        var labels = BuildBranchLabels(patch, inserts);
        var builder = new StringBuilder();

        builder.AppendLine("using System;");
        builder.AppendLine("using System.Linq;");
        builder.AppendLine("using System.Reflection;");
        builder.AppendLine("using Mono.Cecil.Cil;");
        builder.AppendLine("using MonoMod.Cil;");
        builder.AppendLine();
        builder.AppendLine("public static class GeneratedILPatch");
        builder.AppendLine("{");
        builder.AppendLine("    public static void Apply(ILContext context)");
        builder.AppendLine("    {");
        builder.AppendLine("        var cursor = new ILCursor(context);");

        foreach (var label in labels.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (patch.OriginalIndexByNewLabel.TryGetValue(label.Key, out var index))
            {
                builder.AppendLine($"        var {label.Value} = cursor.MarkLabel(cursor.Instrs[{index}]);");
            }
            else
            {
                builder.AppendLine($"        var {label.Value} = cursor.DefineLabel();");
            }
        }

        if (labels.Count > 0)
            builder.AppendLine();

        foreach (var group in patch.Operations
                     .GroupBy(GetOriginalPosition)
                     .OrderByDescending(group => group.Key))
        {
            var groupInserts = group.OfType<InsertOperation>().ToArray();
            var groupDeletes = group.OfType<DeleteOperation>().ToArray();

            builder.AppendLine($"        // Original instruction index {group.Key}.");
            builder.AppendLine($"        cursor.Goto({group.Key});");

            foreach (var insert in groupInserts)
            {
                builder.AppendLine($"        // Insert {insert.Instruction}");
                if (labels.TryGetValue(insert.Instruction.Label, out var labelName))
                    builder.AppendLine($"        cursor.MarkLabel({labelName});");

                AppendEmit(builder, insert.Instruction, labels, "        ");
            }

            foreach (var delete in groupDeletes)
            {
                builder.AppendLine($"        cursor.Goto({group.Key + groupInserts.Length});");
                builder.AppendLine($"        // Delete {delete.Instruction}");
                builder.AppendLine("        cursor.Remove();");
            }

            builder.AppendLine();
        }

        builder.AppendLine("    }");
        builder.AppendLine();
        AppendHelpers(builder);
        builder.AppendLine("}");

        return builder.ToString();
    }

    private static int GetOriginalPosition(PatchOperation operation) => operation switch
    {
        InsertOperation insert => insert.AnchorIndex,
        DeleteOperation delete => delete.Instruction.Index,
        _ => throw new PatchGenerationException($"Unsupported patch operation '{operation.GetType().Name}'.")
    };

    private static Dictionary<string, string> BuildBranchLabels(
        ILPatch.Diff.ILPatch patch,
        IEnumerable<InsertOperation> inserts)
    {
        var targetLabels = inserts
            .SelectMany(insert => GetBranchTargets(insert.Instruction.Operand))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(label => label, StringComparer.Ordinal)
            .ToArray();
        var insertedLabels = inserts
            .Select(insert => insert.Instruction.Label)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var target in targetLabels)
        {
            if (!patch.OriginalIndexByNewLabel.ContainsKey(target) && !insertedLabels.Contains(target))
                throw new PatchGenerationException(
                    $"Branch target '{target}' is neither retained from the original method nor inserted by this patch.");
        }

        return targetLabels.ToDictionary(
            label => label,
            label => $"target_{SanitizeIdentifier(label)}",
            StringComparer.Ordinal);
    }

    private static IEnumerable<string> GetBranchTargets(ILOperand? operand) => operand switch
    {
        BranchOperand branch => [branch.TargetLabel],
        SwitchOperand @switch => @switch.TargetLabels,
        _ => []
    };

    private static string SanitizeIdentifier(string label) => new(
        label.Select(character => char.IsLetterOrDigit(character) ? character : '_').ToArray());

    private static void AppendEmit(
        StringBuilder builder,
        ILInstruction instruction,
        IReadOnlyDictionary<string, string> labels,
        string indent)
    {
        var opcode = $"OpCodes.{GetOpCodeField(instruction.OpCode)}";
        switch (instruction.Operand)
        {
            case null:
                builder.AppendLine($"{indent}cursor.Emit({opcode});");
                break;
            case IntegerOperand integer:
                builder.AppendLine($"{indent}cursor.Emit({opcode}, {FormatInteger(instruction.OpCode, integer.Value)});");
                break;
            case FloatingPointOperand floatingPoint:
                builder.AppendLine($"{indent}cursor.Emit({opcode}, {FormatFloatingPoint(floatingPoint)});");
                break;
            case StringOperand text:
                builder.AppendLine($"{indent}cursor.Emit({opcode}, {JsonSerializer.Serialize(text.Value)});");
                break;
            case TypeOperand type:
                builder.AppendLine($"{indent}cursor.Emit({opcode}, ResolveType({JsonSerializer.Serialize(type.AssemblyQualifiedName)}));");
                break;
            case MethodOperand method:
                builder.AppendLine($"{indent}cursor.Emit({opcode}, ResolveMethod(");
                builder.AppendLine($"{indent}    ResolveType({JsonSerializer.Serialize(method.DeclaringType.AssemblyQualifiedName)}),");
                builder.AppendLine($"{indent}    {JsonSerializer.Serialize(method.Name)},");
                builder.AppendLine($"{indent}    {method.GenericArity},");
                builder.AppendLine($"{indent}    {FormatTypeArray(method.ParameterTypes)}));");
                break;
            case FieldOperand field:
                builder.AppendLine($"{indent}cursor.Emit({opcode}, ResolveField(");
                builder.AppendLine($"{indent}    ResolveType({JsonSerializer.Serialize(field.DeclaringType.AssemblyQualifiedName)}),");
                builder.AppendLine($"{indent}    {JsonSerializer.Serialize(field.Name)}));");
                break;
            case LocalOperand local:
                builder.AppendLine($"{indent}cursor.Emit({opcode}, context.Body.Variables[{local.Index}]);");
                break;
            case ArgumentOperand argument:
                builder.AppendLine($"{indent}cursor.Emit({opcode}, context.Method.Parameters[{argument.Index}]);");
                break;
            case BranchOperand branch:
                builder.AppendLine($"{indent}EmitBranch(cursor, {opcode}, {GetLabelName(labels, branch.TargetLabel)});");
                break;
            case SwitchOperand @switch:
                builder.AppendLine($"{indent}cursor.EmitSwitch(new[] {{ {string.Join(", ", @switch.TargetLabels.Select(label => GetLabelName(labels, label)))} }});");
                break;
            case CallSiteOperand callSite:
                throw new PatchGenerationException(
                    $"Cannot generate a portable MonoMod expression for call site '{callSite.Signature}'.");
            default:
                throw new PatchGenerationException(
                    $"Unsupported IL operand '{instruction.Operand.GetType().Name}'.");
        }
    }

    private static string GetLabelName(IReadOnlyDictionary<string, string> labels, string targetLabel) =>
        labels.TryGetValue(targetLabel, out var labelName)
            ? labelName
            : throw new PatchGenerationException($"Missing generated label for branch target '{targetLabel}'.");

    private static string GetOpCodeField(string opcode) =>
        OpCodeFields.TryGetValue(opcode, out var field)
            ? field
            : throw new PatchGenerationException($"Unsupported opcode '{opcode}'.");

    private static string FormatInteger(string opcode, long value) => opcode switch
    {
        "ldc.i8" => $"{value.ToString(CultureInfo.InvariantCulture)}L",
        "ldc.i4.s" => $"(sbyte){value.ToString(CultureInfo.InvariantCulture)}",
        _ => $"(int){value.ToString(CultureInfo.InvariantCulture)}"
    };

    private static string FormatFloatingPoint(FloatingPointOperand operand)
    {
        var literal = operand.Value.ToString("R", CultureInfo.InvariantCulture);
        return operand.IsSinglePrecision ? $"{literal}f" : $"{literal}d";
    }

    private static string FormatTypeArray(IReadOnlyList<TypeOperand> types) => types.Count == 0
        ? "Type.EmptyTypes"
        : $"new[] {{ {string.Join(", ", types.Select(type => $"ResolveType({JsonSerializer.Serialize(type.AssemblyQualifiedName)})"))} }}";

    private static void AppendHelpers(StringBuilder builder)
    {
        builder.AppendLine("    private const BindingFlags AnyMember = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;");
        builder.AppendLine();
        builder.AppendLine("    private static Type ResolveType(string assemblyQualifiedName) =>");
        builder.AppendLine("        Type.GetType(assemblyQualifiedName, throwOnError: true)!;");
        builder.AppendLine();
        builder.AppendLine("    private static MethodBase ResolveMethod(Type type, string name, int genericArity, Type[] parameterTypes)");
        builder.AppendLine("    {");
        builder.AppendLine("        if (name == \".ctor\")");
        builder.AppendLine("            return type.GetConstructors(AnyMember).Single(candidate => ParametersMatch(candidate.GetParameters(), parameterTypes));");
        builder.AppendLine();
        builder.AppendLine("        if (name == \".cctor\")");
        builder.AppendLine("            return type.TypeInitializer ?? throw new MissingMethodException(type.FullName, name);");
        builder.AppendLine();
        builder.AppendLine("        return type.GetMethods(AnyMember).Single(candidate =>");
        builder.AppendLine("            candidate.Name == name &&");
        builder.AppendLine("            candidate.GetGenericArguments().Length == genericArity &&");
        builder.AppendLine("            ParametersMatch(candidate.GetParameters(), parameterTypes));");
        builder.AppendLine("    }");
        builder.AppendLine();
        builder.AppendLine("    private static FieldInfo ResolveField(Type type, string name) =>");
        builder.AppendLine("        type.GetField(name, AnyMember) ?? throw new MissingFieldException(type.FullName, name);");
        builder.AppendLine();
        builder.AppendLine("    private static bool ParametersMatch(ParameterInfo[] parameters, Type[] parameterTypes) =>");
        builder.AppendLine("        parameters.Length == parameterTypes.Length &&");
        builder.AppendLine("        parameters.Select(parameter => parameter.ParameterType).SequenceEqual(parameterTypes);");
        builder.AppendLine();
        builder.AppendLine("    private static void EmitBranch(ILCursor cursor, OpCode opcode, ILLabel target)");
        builder.AppendLine("    {");
        builder.AppendLine("        switch (opcode.Code)");
        builder.AppendLine("        {");
        builder.AppendLine("            case Code.Br:");
        builder.AppendLine("            case Code.Br_S: cursor.EmitBr(target); break;");
        builder.AppendLine("            case Code.Brfalse:");
        builder.AppendLine("            case Code.Brfalse_S: cursor.EmitBrfalse(target); break;");
        builder.AppendLine("            case Code.Brtrue:");
        builder.AppendLine("            case Code.Brtrue_S: cursor.EmitBrtrue(target); break;");
        builder.AppendLine("            case Code.Beq:");
        builder.AppendLine("            case Code.Beq_S: cursor.EmitBeq(target); break;");
        builder.AppendLine("            case Code.Bge:");
        builder.AppendLine("            case Code.Bge_S: cursor.EmitBge(target); break;");
        builder.AppendLine("            case Code.Bge_Un:");
        builder.AppendLine("            case Code.Bge_Un_S: cursor.EmitBgeUn(target); break;");
        builder.AppendLine("            case Code.Bgt:");
        builder.AppendLine("            case Code.Bgt_S: cursor.EmitBgt(target); break;");
        builder.AppendLine("            case Code.Bgt_Un:");
        builder.AppendLine("            case Code.Bgt_Un_S: cursor.EmitBgtUn(target); break;");
        builder.AppendLine("            case Code.Ble:");
        builder.AppendLine("            case Code.Ble_S: cursor.EmitBle(target); break;");
        builder.AppendLine("            case Code.Ble_Un:");
        builder.AppendLine("            case Code.Ble_Un_S: cursor.EmitBleUn(target); break;");
        builder.AppendLine("            case Code.Blt:");
        builder.AppendLine("            case Code.Blt_S: cursor.EmitBlt(target); break;");
        builder.AppendLine("            case Code.Blt_Un:");
        builder.AppendLine("            case Code.Blt_Un_S: cursor.EmitBltUn(target); break;");
        builder.AppendLine("            case Code.Bne_Un:");
        builder.AppendLine("            case Code.Bne_Un_S: cursor.EmitBneUn(target); break;");
        builder.AppendLine("            case Code.Leave:");
        builder.AppendLine("            case Code.Leave_S: cursor.EmitLeave(target); break;");
        builder.AppendLine("            default: throw new NotSupportedException($\"Unsupported branch opcode: {opcode}\");");
        builder.AppendLine("        }");
        builder.AppendLine("    }");
    }
}

public sealed class PatchGenerationException : Exception
{
    public PatchGenerationException(string message) : base(message) { }
}
