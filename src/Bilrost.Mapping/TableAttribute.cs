namespace Bilrost.Mapping;

/// <summary>
/// Names the relational table a mapped record is written to. The table generator emits the
/// INSERT, UPDATE, DELETE, and SELECT statements from the declared columns, so the statement text
/// is not written by hand.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public class TableAttribute : Attribute
{
    /// <summary>Names the target table.</summary>
    /// <param name="name">Table name, as it appears in the database.</param>
    public TableAttribute(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>Table name, as it appears in the database.</summary>
    public string Name { get; }

    /// <summary>Owning schema; unset means the connection's default schema.</summary>
    public string? Schema { get; set; }
}
