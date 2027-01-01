namespace Bilrost.Csv.SourceGenerators;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Bilrost.SourceGenerators.Shared;

/// <summary>
/// Reads the [Field] attributes of a record and emits its CSV row mapper
/// (<c>CsvMapper</c>) plus its reader factory (<c>NewCsvReader</c>).
/// </summary>
[Generator]
public sealed class CsvSourceGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var members = context.SyntaxProvider.ForAttributeWithMetadataName(
            MappingReader.FieldAttributeName,
            static (node, _) => node is PropertyDeclarationSyntax || node is FieldDeclarationSyntax,
            static (ctx, ct) => MappingReader.Read(ctx));

        context.RegisterSourceOutput(members.Collect(), static (context, members) =>
        {
            foreach (var type in MappingReader.Group(members))
            {
                CsvEmitter.Emit(context, type);
            }
        });
    }
}
