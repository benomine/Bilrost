namespace Bilrost.SourceGenerators.Shared;

using System.Collections.Generic;
using System.Text;
using Microsoft.CodeAnalysis;

/// <summary>
/// Emits the fixed-width side of a mapped record: the column set built from the declared widths,
/// the line mapper, the line writer, and the reader and writer factories. No column list and no
/// slicing lambda is written by hand.
/// </summary>
internal static class FixedWidthEmitter
{
    public static readonly DiagnosticDescriptor NotPartial = new DiagnosticDescriptor(
        "BFWD001", "Mapped record is not partial",
        "Record {0} carries [Field] attributes and must be declared partial for the fixed-width generator", "Bilrost.Mapping", DiagnosticSeverity.Warning, true);

    public static readonly DiagnosticDescriptor NestedNotSupported = new DiagnosticDescriptor(
        "BFWD002", "Nested record is not supported",
        "Record {0} is nested; declare it at namespace level to generate its fixed-width mapping", "Bilrost.Mapping", DiagnosticSeverity.Warning, true);

    public static readonly DiagnosticDescriptor MissingPosition = new DiagnosticDescriptor(
        "BFWD003", "Field position is missing",
        "Member {0}.{1} carries [Field] without an Index; the fixed-width mapping skips it", "Bilrost.Mapping", DiagnosticSeverity.Warning, true);

    public static readonly DiagnosticDescriptor MissingWidth = new DiagnosticDescriptor(
        "BFWD004", "Field width is missing",
        "Member {0}.{1} carries [Field] without a positive Width; the fixed-width mapping skips it", "Bilrost.Mapping", DiagnosticSeverity.Warning, true);

    public static readonly DiagnosticDescriptor NotAssignable = new DiagnosticDescriptor(
        "BFWD005", "Field is not assignable",
        "Member {0}.{1} cannot be assigned from an object initializer; the fixed-width mapping skips it", "Bilrost.Mapping", DiagnosticSeverity.Warning, true);

    public static readonly DiagnosticDescriptor TypeNotSupported = new DiagnosticDescriptor(
        "BFWD006", "Field type is not supported",
        "Member {0}.{1} of type {2} cannot be parsed from a fixed-width column; the fixed-width mapping skips it", "Bilrost.Mapping", DiagnosticSeverity.Warning, true);

    /// <summary>A usable field with its computed column offset.</summary>
    private sealed class Slot
    {
        public FieldModel Field;
        public int Start;
        public int Index;
    }

    public static void Emit(SourceProductionContext context, TypeModel type)
    {
        var full = type.FullDisplayName;

        if (type.IsNested)
        {
            context.ReportDiagnostic(Diagnostic.Create(NestedNotSupported, type.Type.Locations[0], full));
            return;
        }

        if (!type.IsPartial)
        {
            context.ReportDiagnostic(Diagnostic.Create(NotPartial, type.Type.Locations[0], full));
            return;
        }

        // Columns are laid out in Index order; the offsets are summed at compile time, so the
        // column set and the field access match without a runtime layout pass.
        var slots = new List<Slot>();
        int start = 0;

        foreach (var field in type.Ordered())
        {
            if (field.Index < 0)
            {
                context.ReportDiagnostic(Diagnostic.Create(MissingPosition, type.Type.Locations[0], full, field.MemberName));
                continue;
            }

            if (field.Width <= 0)
            {
                context.ReportDiagnostic(Diagnostic.Create(MissingWidth, type.Type.Locations[0], full, field.MemberName));
                continue;
            }

            if (!field.Assignable)
            {
                context.ReportDiagnostic(Diagnostic.Create(NotAssignable, type.Type.Locations[0], full, field.MemberName));
                continue;
            }

            var slot = new Slot { Field = field, Start = start, Index = slots.Count };
            slots.Add(slot);
            start += field.Width;
        }

        if (slots.Count == 0)
        {
            return;
        }

        var columns = new StringBuilder();
        for (int i = 0; i < slots.Count; i++)
        {
            if (i > 0)
            {
                columns.Append(", ");
            }

            columns.Append("new Bilrost.FixedWidth.FixedWidthColumn(")
                .Append(slots[i].Start.ToString()).Append(", ")
                .Append(slots[i].Field.Width.ToString()).Append(")");
        }

        var reads = new StringBuilder();
        var readSlots = 0;

        foreach (var slot in slots)
        {
            if (slot.Field.WriteOnly)
            {
                continue;
            }

            var expression = ParseExpression(slot.Field, slot.Index);
            if (expression is null)
            {
                context.ReportDiagnostic(Diagnostic.Create(TypeNotSupported, type.Type.Locations[0], full, slot.Field.MemberName, slot.Field.MemberTypeDisplay));
                continue;
            }

            reads.Append("        ").Append(slot.Field.MemberName).Append(" = ").Append(expression).Append(',').Append('\n');
            readSlots++;
        }

        var writes = new StringBuilder();

        foreach (var slot in slots)
        {
            if (slot.Field.ReadOnly)
            {
                continue;
            }

            var value = "item." + slot.Field.MemberName;
            string text;

            if (slot.Field.Format is not null)
            {
                text = value + ".ToString(" + MappingReader.Literal(slot.Field.Format)
                    + ", System.Globalization.CultureInfo.InvariantCulture).AsSpan()";
            }
            else if (slot.Field.MemberTypeDisplay == "string")
            {
                text = "(item." + slot.Field.MemberName + "?.ToString() ?? \"\").AsSpan()";
            }
            else
            {
                text = value + ".ToString().AsSpan()";
            }
            var name = "s" + slot.Index;
            writes.Append("        var ").Append(name).Append(" = ").Append(text).Append(";\n");
            writes.Append("        ").Append(name).Append(".Slice(0, System.Math.Min(").Append(name).Append(".Length, ")
                .Append(slot.Field.Width.ToString()).Append(")).CopyTo(line.Slice(")
                .Append(slot.Start.ToString()).Append(", ").Append(slot.Field.Width.ToString()).Append("));\n");
        }

        var code = new StringBuilder();
        code.Append("// <auto-generated/> registered by Bilrost.FixedWidth.SourceGenerators\n");
        code.Append("#nullable enable\n");
        if (type.Namespace is not null)
        {
            code.Append("namespace ").Append(type.Namespace).Append(";\n\n");
        }

        code.Append(type.Accessibility).Append(" partial ").Append(type.Keyword).Append(' ').Append(type.SimpleName).Append('\n').Append("{\n");

        code.Append("    /// <summary>Columns laid out in the [Field] Index order, with the declared widths.</summary>\n");
        code.Append("    public static Bilrost.FixedWidth.FixedWidthColumnSet FixedWidthColumns { get; } = new Bilrost.FixedWidth.FixedWidthColumnSet(new Bilrost.FixedWidth.FixedWidthColumn[] { ").Append(columns).Append(" });\n\n");

        if (readSlots > 0)
        {
            code.Append("    /// <summary>Maps one fixed-width line to this record, from the [Field] offsets.</summary>\n");
            code.Append("    public static System.Func<Bilrost.FixedWidth.FixedWidthLine, ").Append(full).Append("> FixedWidthMapper { get; } = static (Bilrost.FixedWidth.FixedWidthLine line) => new ").Append(full).Append('\n').Append("    {\n");
            code.Append(reads);
            code.Append("    };\n\n");

            code.Append("    /// <summary>Opens a fixed-width reader that maps every record to this record.</summary>\n");
            code.Append("    /// <param name=\"stream\">Fixed-width content to read.</param>\n");
            code.Append("    /// <param name=\"options\">Width, padding, encoding and header settings.</param>\n");
            code.Append("    public static Bilrost.FixedWidth.FixedWidthItemReader<").Append(full).Append("> NewFixedWidthReader(System.IO.Stream stream, Bilrost.FixedWidth.FixedWidthReaderOptions? options = null)\n");
            code.Append("        => new Bilrost.FixedWidth.FixedWidthItemReader<").Append(full).Append(">(stream, FixedWidthColumns, FixedWidthMapper, options);\n\n");
        }

        code.Append("    /// <summary>Renders one record into a padded fixed-width line.</summary>\n");
        code.Append("    public static Bilrost.FixedWidth.FixedWidthLineWriter<").Append(full).Append("> FixedWidthWriter { get; } = static (System.Span<char> line, ").Append(full).Append(" item) =>\n    {\n");
        code.Append(writes);
        code.Append("    };\n\n");

        code.Append("    /// <summary>Opens a fixed-width writer that renders every record with the [Field] layout.</summary>\n");
        code.Append("    /// <param name=\"stream\">Fixed-width target stream.</param>\n");
        code.Append("    /// <param name=\"options\">Padding, header and encoding settings.</param>\n");
        code.Append("    public static Bilrost.FixedWidth.FixedWidthItemWriter<").Append(full).Append("> NewFixedWidthWriter(System.IO.Stream stream, Bilrost.FixedWidth.FixedWidthWriterOptions? options = null)\n");
        code.Append("        => new Bilrost.FixedWidth.FixedWidthItemWriter<").Append(full).Append(">(stream, FixedWidthColumns, FixedWidthWriter, options);\n");
        code.Append("}\n");

        context.AddSource(type.SimpleName + ".FixedWidth.g.cs", Microsoft.CodeAnalysis.Text.SourceText.From(code.ToString(), System.Text.Encoding.UTF8));
    }

    private static string ParseExpression(FieldModel field, int index)
    {
        var type = field.MemberTypeDisplay;
        var column = "line.GetString(" + index.ToString() + ")";

        if (field.Format is not null)
        {
            if (type == "string")
            {
                return column;
            }

            if (HasParseExact(type))
            {
                return type + ".ParseExact(" + column + ", " + MappingReader.Literal(field.Format)
                    + ", System.Globalization.CultureInfo.InvariantCulture)";
            }

            return null;
        }

        if (type == "string")
        {
            return column;
        }

        if (type == "char")
        {
            return column + "[0]";
        }

        if (MappingReader.IsSpanParsable(field.MemberType))
        {
            return type + ".Parse(" + column + ")";
        }

        if (field.MemberType.TypeKind == TypeKind.Enum)
        {
            return "System.Enum.Parse<" + type + ">(" + column + ")";
        }

        return null;
    }

    private static bool HasParseExact(string type)
    {
        return type switch
        {
            "System.DateTime" or "System.DateTimeOffset" or "System.DateOnly" or "System.TimeOnly" or "System.TimeSpan" => true,
            _ => false,
        };
    }
}
