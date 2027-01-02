namespace Bilrost.Mapping;

using System.Diagnostics.CodeAnalysis;

/// <summary>
/// <c>[Field]</c> for a date field. The format string is a date pattern, so the editor colors it as
/// one; the field position, width, column, and database type work exactly as on <see cref="FieldAttribute"/>.
/// </summary>
public sealed class DateFieldAttribute : FieldAttribute
{
    /// <summary>Names the field with the logical column name used by the source and the sink.</summary>
    /// <param name="name">Column header, Excel key, and default database column name.</param>
    public DateFieldAttribute(string name) : base(name) { }

    /// <summary>Date format pattern, for example <c>dd/MM/yyyy</c>. Unset means the invariant pattern.</summary>
    [StringSyntax(StringSyntaxAttribute.DateOnlyFormat)]
    public new string? Format { get => base.Format; set => base.Format = value; }
}

/// <summary>
/// <c>[Field]</c> for a time field. The format string is a time pattern, so the editor colors it as one.
/// </summary>
public sealed class TimeFieldAttribute : FieldAttribute
{
    /// <summary>Names the field with the logical column name used by the source and the sink.</summary>
    /// <param name="name">Column header, Excel key, and default database column name.</param>
    public TimeFieldAttribute(string name) : base(name) { }

    /// <summary>Time format pattern, for example <c>HH:mm:ss</c>. Unset means the invariant pattern.</summary>
    [StringSyntax(StringSyntaxAttribute.TimeOnlyFormat)]
    public new string? Format { get => base.Format; set => base.Format = value; }
}

/// <summary>
/// <c>[Field]</c> for a date and time field. The format string is a combined pattern, so the editor
/// colors it as one.
/// </summary>
public sealed class DateTimeFieldAttribute : FieldAttribute
{
    /// <summary>Names the field with the logical column name used by the source and the sink.</summary>
    /// <param name="name">Column header, Excel key, and default database column name.</param>
    public DateTimeFieldAttribute(string name) : base(name) { }

    /// <summary>Date and time format pattern, for example <c>yyyy-MM-dd HH:mm:ss</c>. Unset means the invariant pattern.</summary>
    [StringSyntax(StringSyntaxAttribute.DateTimeFormat)]
    public new string? Format { get => base.Format; set => base.Format = value; }
}

/// <summary>
/// <c>[Field]</c> for a duration field. The format string is a duration pattern, so the editor colors
/// it as one.
/// </summary>
public sealed class TimeSpanFieldAttribute : FieldAttribute
{
    /// <summary>Names the field with the logical column name used by the source and the sink.</summary>
    /// <param name="name">Column header, Excel key, and default database column name.</param>
    public TimeSpanFieldAttribute(string name) : base(name) { }

    /// <summary>Duration format pattern, for example <c>c</c> or <c>hh\:mm\:ss</c>. Unset means the invariant pattern.</summary>
    [StringSyntax(StringSyntaxAttribute.TimeSpanFormat)]
    public new string? Format { get => base.Format; set => base.Format = value; }
}

/// <summary>
/// <c>[Field]</c> for a numeric field. The format string is a numeric pattern, so the editor colors
/// it as one.
/// </summary>
public sealed class NumericFieldAttribute : FieldAttribute
{
    /// <summary>Names the field with the logical column name used by the source and the sink.</summary>
    /// <param name="name">Column header, Excel key, and default database column name.</param>
    public NumericFieldAttribute(string name) : base(name) { }

    /// <summary>Numeric format pattern, for example <c>N2</c> or <c>0.000</c>. Unset means the invariant pattern.</summary>
    [StringSyntax(StringSyntaxAttribute.NumericFormat)]
    public new string? Format { get => base.Format; set => base.Format = value; }
}

/// <summary>
/// <c>[Field]</c> for a GUID field. The format string is a GUID pattern, so the editor colors it as one.
/// </summary>
public sealed class GuidFieldAttribute : FieldAttribute
{
    /// <summary>Names the field with the logical column name used by the source and the sink.</summary>
    /// <param name="name">Column header, Excel key, and default database column name.</param>
    public GuidFieldAttribute(string name) : base(name) { }

    /// <summary>GUID format pattern, for example <c>D</c> or <c>N</c>. Unset means the invariant pattern.</summary>
    [StringSyntax(StringSyntaxAttribute.GuidFormat)]
    public new string? Format { get => base.Format; set => base.Format = value; }
}

/// <summary>
/// <c>[Field]</c> for an enumeration field. The format string is an enumeration specifier, so the
/// editor colors it as one.
/// </summary>
public sealed class EnumFieldAttribute : FieldAttribute
{
    /// <summary>Names the field with the logical column name used by the source and the sink.</summary>
    /// <param name="name">Column header, Excel key, and default database column name.</param>
    public EnumFieldAttribute(string name) : base(name) { }

    /// <summary>Enumeration specifier, for example <c>G</c>, <c>D</c>, or <c>X</c>. Unset means the invariant pattern.</summary>
    [StringSyntax(StringSyntaxAttribute.EnumFormat)]
    public new string? Format { get => base.Format; set => base.Format = value; }
}

/// <summary>
/// <c>[Field]</c> for a primary key field. It carries the same properties as <see cref="FieldAttribute"/>,
/// and marks the field as part of the table key: the table generator puts it in the <c>WHERE</c> clause
/// of the UPDATE and DELETE statements, and in the primary key of the created table.
/// </summary>
public sealed class KeyFieldAttribute : FieldAttribute
{
    /// <summary>Names the field with the logical column name used by the source and the sink.</summary>
    /// <param name="name">Column header, Excel key, and default database column name.</param>
    public KeyFieldAttribute(string name) : base(name) { }
}
