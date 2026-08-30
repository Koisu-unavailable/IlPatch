# ILPatch

ILPatch compares the IL for one method in two .NET assemblies and writes a MonoMod `ILCursor` patch that transforms the old method into the new one.

```sh
dotnet run --project src/ILPatch.Cli -- old.dll new.dll --method "Namespace.Type.Method"
```

The method name must identify exactly one method. Overloads are deliberately rejected until signature syntax is added.

The generated patch uses instruction indices from the original method as stable anchors and creates MonoMod labels for branch targets. It applies edits from back to front, so inserting or deleting an instruction cannot shift a later anchor.

## Development

```sh
dotnet test
```
