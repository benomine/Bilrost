namespace Bilrost.Data;

/// <summary>
/// One column of a table mapped by a record: its name, the database type declared by its
/// <c>[Field]</c> attribute, its declared width, and whether it belongs to the primary key.
/// The generated <c>DbColumns</c> of a mapped record is a list of these, and a dialect turns them
/// into a <c>CREATE TABLE</c> body.
/// </summary>
public sealed record TableColumn
{
    /// <summary>Creates a column descriptor. Blank names are rejected, matching the mapping attributes.</summary>
    public TableColumn(string name, System.Data.DbType dbType, int? width, bool isKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        DbType = dbType;
        Width = width;
        IsKey = isKey;
    }

    /// <summary>Column name, taken from <c>Column</c> when declared, otherwise from the mapping name.</summary>
    public string Name { get; }

    /// <summary>Database type used to bind the field and to type the column.</summary>
    public System.Data.DbType DbType { get; }

    /// <summary>Declared width in characters, used to size a string column; null when unbounded.</summary>
    public int? Width { get; }

    /// <summary>True when the field is marked <c>[KeyField]</c>, so the column joins the primary key.</summary>
    public bool IsKey { get; }
}
