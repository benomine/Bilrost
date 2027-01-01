namespace Bilrost.Data.SourceGenerators;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Bilrost.SourceGenerators.Shared;

/// <summary>
/// Reads the [Field] attributes of a record and emits its provider-neutral parameter factory
/// (<c>DbParameters</c>), its value binder (<c>DbBinder</c>) and its writer factory
/// (<c>NewDbWriter</c>).
/// </summary>
[Generator]
public sealed class DbSourceGenerator : IIncrementalGenerator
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
                DbEmitter.Emit(context, type);
            }
        });
    }
}
