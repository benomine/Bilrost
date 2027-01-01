namespace Bilrost.Mapping;

using System.Data;

/// <summary>
/// Declares one mapped field of a batch record. The same attribute feeds the CSV reader mapper,
/// the fixed-width layout, the Excel keys, and the database parameter binder: the generators in the
/// adapter packages read it and emit the delegates.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class FieldAttribute : Attribute
{
    /// <summary>Names the field with the logical column name used by the source and the sink.</summary>
    /// <param name="name">Column header, Excel key, and default database column name.</param>
    public FieldAttribute(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>Logical field name, as it appears in the source header and in the target column.</summary>
    public string Name { get; }

    /// <summary>Position of the field in the record, zero-based. <c>-1</c> means the field is not positional.</summary>
    public int Index { get; set; } = -1;

    /// <summary>Database column name; defaults to <see cref="Name"/>.</summary>
    public string? Column { get; set; }

    /// <summary>Database type of the parameter; defaults to the type of the property.</summary>
    public DbType DbType { get; set; } = DbType.Object;

    /// <summary>
    /// Parse and format pattern, for example <c>dd/MM/yyyy</c>. Unset means the invariant pattern.
    /// The pattern follows the field type: date, time, timespan, numeric, GUID, or enum specifiers.
    /// </summary>
    public string? Format { get; set; }

    /// <summary>Fixed-width column width, in characters. Zero means the field is not fixed-width.</summary>
    public int Width { get; set; }

    /// <summary>When true, the field is written to the sink but never read from the source.</summary>
    public bool WriteOnly { get; set; }

    /// <summary>When true, the field is read from the source but never written to the sink.</summary>
    public bool ReadOnly { get; set; }
}