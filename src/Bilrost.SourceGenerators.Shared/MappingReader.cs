namespace Bilrost.SourceGenerators.Shared;

using System.Collections.Generic;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>One [Field]-annotated member of a mapped record.</summary>
internal sealed class FieldModel
{
    public string MemberName;
    public string Name;
    public int Index = -1;
    public string Column;
    public string DbTypeDisplay;
    public string Format;
    public int Width;
    public bool WriteOnly;
    public bool ReadOnly;
    public bool IsKey;
    public bool Assignable;
    public ITypeSymbol MemberType;
    public string MemberTypeDisplay;
}

/// <summary>A mapped record and one of its annotated members, read from the pipeline.</summary>
internal sealed class MemberModel
{
    public INamedTypeSymbol Type;
    public string Keyword;
    public bool IsPartial;
    public bool IsNested;
    public FieldModel Field;
    public string TableName;
    public string TableSchema;
}

/// <summary>All annotated members of one mapped record.</summary>
internal sealed class TypeModel
{
    public INamedTypeSymbol Type;
    public string Keyword;
    public bool IsPartial;
    public bool IsNested;
    public string TableName;
    public string TableSchema;
    public readonly List<FieldModel> Fields = [];

    public string FullDisplayName => Type.ToDisplayString(MappingReader.Display);
    public string Accessibility => AccessibilityOf(Type);
    public string Namespace => Type.ContainingNamespace is INamespaceSymbol ns && !ns.IsGlobalNamespace
        ? ns.ToDisplayString()
        : null;
    public string SimpleName => Type.Name;

    /// <summary>Annotated members ordered by their declared position, stable within a position.</summary>
    public List<FieldModel> Ordered()
    {
        var copy = new List<FieldModel>(Fields);
        copy.Sort((a, b) =>
        {
            int byIndex = a.Index.CompareTo(b.Index);
            return byIndex != 0 ? byIndex : 0;
        });
        return copy;
    }

    private static string AccessibilityOf(INamedTypeSymbol type)
    {
        return type.DeclaredAccessibility == Microsoft.CodeAnalysis.Accessibility.Public ? "public" : "internal";
    }
}

/// <summary>
/// Reads the [Field] attributes from the Roslyn pipeline: the attribute arguments are compile-time
/// constants, so the whole mapping (position, column, database type, format, width) is known before
/// the generated code is emitted.
/// </summary>
internal static class MappingReader
{
    public const string FieldAttributeName = "Bilrost.Mapping.FieldAttribute";

    public static readonly SymbolDisplayFormat Display = new SymbolDisplayFormat(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    /// <summary>Reads one annotated member; returns null when it cannot be mapped.</summary>
    public static MemberModel Read(GeneratorSyntaxContext context)
    {
        var member = context.SemanticModel.GetDeclaredSymbol(context.Node);
        ITypeSymbol memberType;
        if (member is IFieldSymbol field)
        {
            memberType = field.Type;
        }
        else if (member is IPropertySymbol property)
        {
            memberType = property.Type;
        }
        else
        {
            return null;
        }

        var data = FindFieldAttribute(member);
        if (data is null)
        {
            return null;
        }

        var type = member.ContainingType;
        if (type is null)
        {
            return null;
        }

        var keyword = KeywordOf(type);
        if (keyword is null)
        {
            return null;
        }

        var model = new FieldModel
        {
            MemberName = member.Name,
            MemberType = memberType,
            MemberTypeDisplay = memberType.ToDisplayString(Display),
            Assignable = IsAssignable(member),
            IsKey = IsKeyAttribute(data.AttributeClass)
        };
        foreach (var argument in data.ConstructorArguments)
        {
            model.Name = argument.Value as string;
            break;
        }

        foreach (var named in data.NamedArguments)
        {
            switch (named.Key)
            {
                case "Index":
                    model.Index = (int)named.Value.Value;
                    break;
                case "Column":
                    model.Column = named.Value.Value as string;
                    break;
                case "DbType":
                    model.DbTypeDisplay = EnumMemberOf(named.Value.Type, (int)named.Value.Value);
                    break;
                case "Format":
                    model.Format = named.Value.Value as string;
                    break;
                case "Width":
                    model.Width = (int)named.Value.Value;
                    break;
                case "WriteOnly":
                    model.WriteOnly = (bool)named.Value.Value;
                    break;
                case "ReadOnly":
                    model.ReadOnly = (bool)named.Value.Value;
                    break;
            }
        }

        var table = FindTableAttribute(type);

        return new MemberModel
        {
            Type = type,
            Keyword = keyword,
            IsPartial = IsPartial(type),
            IsNested = type.ContainingType is not null,
            Field = model,
            TableName = FirstArgumentOf(table),
            TableSchema = NamedArgumentOf(table, "Schema"),
        };
    }

    /// <summary>Groups members by record, keeping the declaration order of the records.</summary>
    public static List<TypeModel> Group(IEnumerable<MemberModel> members)
    {
        var map = new Dictionary<INamedTypeSymbol, TypeModel>(SymbolEqualityComparer.Default);
        var order = new List<TypeModel>();
        foreach (var member in members)
        {
            if (member is null)
            {
                continue;
            }

            if (!map.TryGetValue(member.Type, out var type))
            {
                type = new TypeModel
                {
                    Type = member.Type,
                    Keyword = member.Keyword,
                    IsPartial = member.IsPartial,
                    IsNested = member.IsNested,
                    TableName = member.TableName,
                    TableSchema = member.TableSchema,
                };
                map[member.Type] = type;
                order.Add(type);
            }

            type.Fields.Add(member.Field);
        }

        return order;
    }

    /// <summary>True when the type implements <c>ISpanParsable&lt;itself&gt;</c>, so a span parse is emitted.</summary>
    public static bool IsSpanParsable(ITypeSymbol type)
    {
        foreach (var iface in type.AllInterfaces)
        {
            if (iface.ToDisplayString(Display) == "System.ISpanParsable<" + type.ToDisplayString(Display) + ">")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The database type of a member when the attribute does not set one.</summary>
    public static string DefaultDbType(string display)
    {
        return display switch
        {
            "byte" => "System.Data.DbType.Byte",
            "sbyte" => "System.Data.DbType.SByte",
            "short" => "System.Data.DbType.Int16",
            "ushort" => "System.Data.DbType.UInt16",
            "int" => "System.Data.DbType.Int32",
            "uint" => "System.Data.DbType.UInt32",
            "long" => "System.Data.DbType.Int64",
            "ulong" => "System.Data.DbType.UInt64",
            "float" => "System.Data.DbType.Single",
            "double" => "System.Data.DbType.Double",
            "decimal" => "System.Data.DbType.Decimal",
            "bool" => "System.Data.DbType.Boolean",
            "char" => "System.Data.DbType.String",
            "string" => "System.Data.DbType.String",
            "System.Guid" => "System.Data.DbType.Guid",
            "System.DateTime" => "System.Data.DbType.DateTime",
            "System.DateTimeOffset" => "System.Data.DbType.DateTimeOffset",
            "System.TimeSpan" => "System.Data.DbType.Time",
            "System.DateOnly" => "System.Data.DbType.Date",
            "System.TimeOnly" => "System.Data.DbType.Time",
            _ => null,
        };
    }

    /// <summary>Escapes text for a generated string literal.</summary>
    public static string Literal(string text)
    {
        var builder = new System.Text.StringBuilder("\"");
        foreach (var c in text)
        {
            switch (c)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                case '\0': builder.Append("\\0"); break;
                default: builder.Append(c); break;
            }
        }

        return builder.Append("\"").ToString();
    }

    /// <summary>
    /// Cheap syntax filter: true when a member carries an attribute named <c>Field</c> or a variant
    /// ending with <c>Field</c>, such as <c>DateField</c> or <c>GuidField</c>. The symbol check in
    /// <see cref="FindFieldAttribute"/> then confirms that the attribute derives from the mapping attribute.
    /// </summary>
    public static bool HasFieldCandidate(SyntaxNode node)
    {
        SyntaxList<AttributeListSyntax> lists = node is PropertyDeclarationSyntax property
            ? property.AttributeLists
            : node is FieldDeclarationSyntax field ? field.AttributeLists : default;

        foreach (var list in lists)
        {
            foreach (var attribute in list.Attributes)
            {
                var name = attribute.Name.ToString();
                if (name.EndsWith("Attribute"))
                {
                    name = name.Substring(0, name.Length - "Attribute".Length);
                }

                if (name.EndsWith("Field"))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static AttributeData FindFieldAttribute(ISymbol member)
    {
        foreach (var data in member.GetAttributes())
        {
            if (IsFieldAttribute(data.AttributeClass))
            {
                return data;
            }
        }

        return null;
    }

    /// <summary>True for <c>[Field]</c> and for the typed variants derived from it, such as <c>[DateField]</c>.</summary>
    private static bool IsFieldAttribute(INamedTypeSymbol ctor)
    {
        for (var type = ctor; type is not null; type = type.BaseType)
        {
            if (type.Name == "FieldAttribute"
                && type.ContainingNamespace is INamespaceSymbol ns
                && ns.ToDisplayString() == "Bilrost.Mapping")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True for <c>[KeyField]</c>, the variant that marks a table key field.</summary>
    private static bool IsKeyAttribute(INamedTypeSymbol ctor)
    {
        return ctor is INamedTypeSymbol named
            && named.Name == "KeyFieldAttribute"
            && named.ContainingNamespace is INamespaceSymbol ns
            && ns.ToDisplayString() == "Bilrost.Mapping";
    }

    /// <summary>The <c>[Table]</c> attribute of the record, when it declares one.</summary>
    private static AttributeData FindTableAttribute(INamedTypeSymbol type)
    {
        foreach (var data in type.GetAttributes())
        {
            if (data.AttributeClass is INamedTypeSymbol named
                && named.Name == "TableAttribute"
                && named.ContainingNamespace is INamespaceSymbol ns
                && ns.ToDisplayString() == "Bilrost.Mapping")
            {
                return data;
            }
        }

        return null;
    }

    /// <summary>Reads the positional name of an attribute as a string.</summary>
    private static string FirstArgumentOf(AttributeData data)
    {
        if (data is null)
        {
            return null;
        }

        foreach (var argument in data.ConstructorArguments)
        {
            return argument.Value as string;
        }

        return null;
    }

    /// <summary>Reads one named argument of an attribute as a string.</summary>
    private static string NamedArgumentOf(AttributeData data, string key)
    {
        if (data is null)
        {
            return null;
        }

        foreach (var named in data.NamedArguments)
        {
            if (named.Key == key)
            {
                return named.Value.Value as string;
            }
        }

        return null;
    }

    private static string EnumMemberOf(ITypeSymbol enumType, int value)
    {
        if (enumType is INamedTypeSymbol named)
        {
            foreach (var field in named.GetMembers())
            {
                if (field is IFieldSymbol f && f.HasConstantValue && Equals(f.ConstantValue, value))
                {
                    return named.ToDisplayString(Display) + "." + f.Name;
                }
            }
        }

        return "System.Data.DbType.Object";
    }

    private static bool IsAssignable(ISymbol member)
    {
        if (member is IFieldSymbol field)
        {
            return !field.IsReadOnly && !field.IsStatic;
        }

        if (member is IPropertySymbol property)
        {
            return property.SetMethod is not null && !property.SetMethod.IsStatic;
        }

        return false;
    }

    private static string KeywordOf(INamedTypeSymbol type)
    {
        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            var node = reference.GetSyntax();
            if (node is RecordDeclarationSyntax record)
            {
                return record.ChildTokens().Any(token => token.IsKind(SyntaxKind.StructKeyword))
                    ? "record struct"
                    : "record";
            }

            if (node is StructDeclarationSyntax)
            {
                return "struct";
            }

            if (node is ClassDeclarationSyntax)
            {
                return "class";
            }
        }

        return null;
    }

    private static bool IsPartial(INamedTypeSymbol type)
    {
        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is TypeDeclarationSyntax declaration
                && declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
            {
                return true;
            }
        }

        return false;
    }
}