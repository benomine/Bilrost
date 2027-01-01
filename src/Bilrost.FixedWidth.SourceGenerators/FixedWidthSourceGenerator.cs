namespace Bilrost.FixedWidth.SourceGenerators;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Bilrost.SourceGenerators.Shared;

/// <summary>
/// Reads the [Field] attributes of a record and emits its fixed-width column set, line mapper,
/// line writer, plus its reader and writer factories.
/// </summary>
[Generator]
public sealed class FixedWidthSourceGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var members = context.SyntaxProvider.CreateSyntaxProvider(
            static (node, _) => MappingReader.HasFieldCandidate(node),
            static (ctx, ct) => MappingReader.Read(ctx));

        context.RegisterSourceOutput(members.Collect(), static (context, members) =>
        {
            foreach (var type in MappingReader.Group(members))
            {
                FixedWidthEmitter.Emit(context, type);
            }
        });
    }
}
