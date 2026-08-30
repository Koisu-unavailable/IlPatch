namespace ILPatch.Diff;

/// <summary>
/// A reader-independent edit script. New-to-old label mapping makes it possible
/// for a generator to preserve branch destinations even after offsets move.
/// </summary>
public sealed class ILPatch
{
    public ILPatch(
        IReadOnlyList<PatchOperation> operations,
        IReadOnlyDictionary<string, int>? originalIndexByNewLabel = null)
    {
        Operations = operations ?? throw new ArgumentNullException(nameof(operations));
        OriginalIndexByNewLabel = originalIndexByNewLabel ?? new Dictionary<string, int>();
    }

    public IReadOnlyList<PatchOperation> Operations { get; }

    /// <summary>
    /// For each retained new instruction label, gives its index in the original
    /// method. Labels missing from this map name inserted instructions.
    /// </summary>
    public IReadOnlyDictionary<string, int> OriginalIndexByNewLabel { get; }
}
