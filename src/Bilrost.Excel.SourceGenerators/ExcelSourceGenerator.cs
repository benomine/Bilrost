namespace Bilrost.Excel.SourceGenerators;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Bilrost.SourceGenerators.Shared;

/// <summary>
/// Reads the [Field] attributes of a record and emits its Excel row mapper over the MiniExcel row
/// dictionary, keyed by the declared column names, plus its reader factory.
/// </summary>
[Generator]
public sealed class ExcelSourceGenerator : IIncrementalGenerator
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
                ExcelEmitter.Emit(context, type);
            }
        });
    }
}
