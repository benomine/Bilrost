# Mapping attributes

`Bilrost.Mapping` defines one attribute, `[Field]`, that describes a record field once and feeds four
source generators: the CSV row mapper, the fixed-width layout, the Excel row keys, and the database
parameter binder. Each adapter package ships the generator for its format, so the delegates you used to
write by hand (a row lambda, a column set, a parameter array) are emitted from the attributes at
compile time.

```shell
dotnet add package Bilrost.Mapping
dotnet add package Bilrost.Csv.SourceGenerators
dotnet add package Bilrost.FixedWidth.SourceGenerators
dotnet add package Bilrost.Excel.SourceGenerators
dotnet add package Bilrost.Data.SourceGenerators
```

Add only the generator packages for the formats the project uses. The generator packages carry
analyzers and no runtime code, so they never ship to the application.

## Declaring the fields

The record must be `partial`, because the generators add members to it. The attribute targets
properties and fields:

```csharp
using Bilrost.Mapping;

public partial record MappedPerson
{
    [Field("id", Index = 0, Column = "id", Width = 4)]
    public int Id { get; init; }

    [Field("name", Index = 1, Width = 20)]
    public string Name { get; init; } = string.Empty;

    [Field("date_of_birth", Index = 2, Column = "dob", Format = "dd/MM/yyyy", Width = 10)]
    public DateOnly DateOfBirth { get; init; }
}
```

| Property | Meaning |
|---|---|
| `Index` | Zero-based position of the field in the record. `-1` means the field is not positional. |
| `Column` | Database parameter name; defaults to `Name`. |
| `DbType` | `System.Data.DbType` of the parameter; defaults to the type of the property. |
| `Format` | Parse and format pattern, such as `dd/MM/yyyy`. Unset means the invariant pattern. The pattern follows the field type: date, time, timespan, numeric, GUID, or enum specifiers. Parsing honors it only for the types that expose `ParseExact` (`DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`). |
| `Width` | Fixed-width column width in characters. Zero means the field is not fixed-width. |
| `WriteOnly` | The field is written to the sink and never read from the source. |
| `ReadOnly` | The field is read from the source and never written to the sink. |

The attribute arguments are compile-time constants, so they must be literals. `Index` and `Width` drive
the layout; `Column`, `DbType` and `Format` drive the database binding; `Format` also drives the text
parsing and rendering, so the same pattern reads and writes the field.

## Typed field attributes

`FieldAttribute` is the base class of seven typed variants that carry the same properties and add
editor coloring to `Format`, so a pattern is highlighted as the syntax of its own type:

| Attribute | Field type it is meant for | `Format` is colored as |
|---|---|---|
| `[DateField]` | `DateOnly` | `DateOnly` patterns, such as `dd/MM/yyyy` |
| `[TimeField]` | `TimeOnly` | `TimeOnly` patterns, such as `HH:mm:ss` |
| `[DateTimeField]` | `DateTime` and `DateTimeOffset` | `DateTime` patterns, such as `yyyy-MM-dd HH:mm` |
| `[TimeSpanField]` | `TimeSpan` | `TimeSpan` patterns, such as `c` |
| `[NumericField]` | `int`, `decimal`, `double` and friends | numeric format specifiers, such as `N2` |
| `[GuidField]` | `Guid` | GUID format specifiers, such as `D` |
| `[EnumField]` | an enum | enum format specifiers, such as `G` |

```csharp
[NumericField("total", Index = 0, Width = 8)]
public decimal Total { get; init; }

[GuidField("key", Index = 1, Width = 36)]
public Guid Key { get; init; }
```

The generators accept the variants wherever they accept `[Field]`: the reader walks the inheritance
chain, so every variant is read as a mapping attribute. They add no properties and no defaults, so the
behavior stays the same. Only the coloring changes.

A `Format` on a numeric, GUID, or enum field shapes the written text of the fixed-width writer, and the
pattern is only a hint for the editor there. Reading such a field through a pattern is not supported:
the CSV and fixed-width generators report `BCSV005` or `BFWD006` and skip the field, so leave `Format`
unset for them and let the invariant parse read the value.

## What each generator emits

The CSV generator emits the row mapper and a reader factory:

```csharp
var reader = MappedPerson.NewCsvReader(File.OpenRead("people.csv"), new CsvSpec());
while (await reader.ReadAsync(CancellationToken.None) is { } person)
{
    // The mapper parses each column by its Index, using Format when declared.
}
```

Generated members: `CsvMapper` (a `CsvRowFunc<T>` reading columns by `Index`) and
`NewCsvReader(Stream, CsvSpec)`.

The fixed-width generator lays out the columns by adding the declared `Width` values in `Index` order,
and emits the column set, the line mapper, the line writer, and both factories:

```csharp
using var writer = MappedPerson.NewFixedWidthWriter(File.Create("people.dat"));
await writer.WriteAsync(new MappedPerson[]
{
    new MappedPerson { Id = 7, Name = "Ada", DateOfBirth = new DateOnly(1892, 12, 27) },
}, CancellationToken.None);

using var reader = MappedPerson.NewFixedWidthReader(File.OpenRead("people.dat"));
var person = await reader.ReadAsync(CancellationToken.None);
```

Generated members: `FixedWidthColumns` (a `FixedWidthColumnSet`), `FixedWidthMapper`
(`Func<FixedWidthLine, T>`), `FixedWidthWriter` (`FixedWidthLineWriter<T>`),
`NewFixedWidthReader(Stream, FixedWidthReaderOptions?)`, and
`NewFixedWidthWriter(Stream, FixedWidthWriterOptions?)`. Rendering uses `Format` with the invariant
culture, so a written line reads back to the same record.

The Excel generator emits the row mapper keyed by `Column` (falling back to `Name`) and a reader
factory. MiniExcel builds a sheet by reflecting over the properties of the record, so there is no
generated writer delegate:

```csharp
using var source = new MemoryStream();

await using (var writer = new MiniExcelItemWriter<MappedAccount>(source, "people"))
{
    await writer.WriteAsync(new MappedAccount[] { new MappedAccount { Id = 12, Name = "Ada" } },
        CancellationToken.None);
}

// The writer owns the stream, so the sheet is read back from the bytes it flushed.
await using var reader = MappedAccount.NewExcelReader(new MemoryStream(source.ToArray()), "people");
var account = await reader.ReadAsync(CancellationToken.None);
```

Generated members: `ExcelMapper` (`Func<IDictionary<string, object?>, T>`) and
`NewExcelReader(Stream, string sheetName, MiniExcelReaderOptions?)`.

The database generator emits the parameter array, the value binder, and the writer factory:

```csharp
var writer = MappedPerson.NewDbWriter(
    () => new SqlConnection(connectionstring),
    "insert into people (id, name, dob) values (@id, @name, @dob)");
await writer.WriteAsync(chunk, CancellationToken.None);
```

Generated members: `DbParameters` (`Func<DbConnection, DbParameter[]>`), `DbBinder`
(`Action<T, Span<DbParameter>>`), and
`NewDbWriter(Func<DbConnection> connectionFactory, string sql, bool transactional = true)`.
A `DateOnly` field binds as a `DateTime` at midnight, matching the `Date` parameter type.

## Table and generated statements

`[Table]` names the table the record maps to, on the record itself, and `[KeyField]` marks the fields
that form its primary key. The database generator then emits the four statements, built from the
declared columns in `Index` order:

```csharp
using Bilrost.Mapping;

[Table("CUSTOMER", Schema = "sales")]
public partial record MappedCustomer
{
    [KeyField("id", Index = 0, Column = "CUSTOMER_ID")]
    public int Id { get; init; }

    [Field("name", Index = 1, Column = "NAME")]
    public string Name { get; init; } = string.Empty;

    [DateField("date_of_birth", Index = 2, Column = "DOB", Format = "dd/MM/yyyy")]
    public DateOnly DateOfBirth { get; init; }
}
```

| Member | Content |
|---|---|
| `DbTable` | Table name, schema-qualified when a schema is declared (`sales.CUSTOMER`). |
| `DbColumns` | Column names in `Index` order, skipping `WriteOnly` fields. |
| `DbSchema` / `DbTableName` | Schema declared by `[Table]` (null when absent) and table name, unqualified. |
| `DbTableColumns` | One `Bilrost.Data.TableColumn` per mapped column: name, `DbType`, declared `Width`, and the `[KeyField]` flag. |
| `InsertSql` | `INSERT INTO sales.CUSTOMER (CUSTOMER_ID, NAME, DOB) VALUES (@CUSTOMER_ID, @NAME, @DOB)`. |
| `UpdateSql` | `SET` on the non-key columns, `WHERE` on the key columns. |
| `DeleteSql` | `DELETE FROM` with a `WHERE` on the key columns. |
| `SelectSql` | `SELECT` of the `DbColumns` from the table. |
| `NewDbInsertWriter` / `NewDbUpdateWriter` / `NewDbDeleteWriter` | Writers for the generated statements, with the generated parameters and binder; only `connectionFactory` and `transactional` are passed. |
| `NewDbCreateTableSql(dialect)` / `NewDbDropTableSql(dialect)` | Idempotent DDL for the table, built by the dialect: each engine types every column with its own column type (`BIGINT`/`INTEGER`, `VARCHAR(30)`/`TEXT`, `UUID`/`UNIQUEIDENTIFIER`/`TEXT`), quotes the identifiers, qualifies the schema, and puts the `[KeyField]` columns in the primary key. |

The text is provider-neutral: identifiers are bare and parameters are named `@name`. Quote it through
`ISqlDialect` (`QuoteIdentifier`, `Qualify`) when you send it to a database that needs its own
delimiters, and keep the parameter names as they are. `UpdateSql` and `DeleteSql` are emitted only when
the record declares a key, and `UpdateSql` also needs at least one non-key field.

```csharp
using var insert = MappedCustomer.NewDbInsertWriter(() => new SqliteConnection(connectionstring));
await insert.WriteAsync(chunk, CancellationToken.None);
await insert.CommitAsync(CancellationToken.None);
```

The writer is transactional by default, so a chunk is committed with `CommitAsync` at each chunk
boundary; disposing the writer rolls back what is not committed. `RowsAffected` counts the rows the
chunk executed.

The table itself comes from the same columns, typed by the engine you write to:

```csharp
var dialect = new PostgresSqlDialect("bilrost");
using var setup = new NpgsqlConnection(connectionstring);
setup.Open();

using var create = new NpgsqlCommand(MappedCustomer.NewDbCreateTableSql(dialect), setup);
await create.ExecuteNonQueryAsync(CancellationToken.None);
```

`DbTableColumns` is the shared contract: the name, `DbType`, `Width`, and key flag of every mapped
field. The dialect turns it into the primary key and the column types, so the same record gives
`"CUSTOMER_ID" BIGINT` on Postgres, `[CUSTOMER_ID] BIGINT` on SQL Server, and `"CUSTOMER_ID" INTEGER`
on SQLite. The DDL members are emitted only when the project references `Bilrost.Data`.

## Diagnostics

Each generator reports a warning when the attributes cannot form a layout for its format, so the gap
shows up in the build log instead of as a missing member:

| Code | Meaning |
|---|---|
| `BCSV001`..`BCSV005` | CSV: record not partial, nested record, missing `Index`, field not assignable, field type not supported. |
| `BFWD001`..`BFWD006` | Fixed-width: record not partial, nested record, missing `Index`, missing `Width`, field not assignable, field type not supported. |
| `BXLS001`..`BXLS004` | Excel: record not partial, nested record, field not assignable, field type not supported. |
| `BDB001`..`BDB004` | Database: record not partial, nested record, missing `Index`, field type not supported. |
| `BDB005` | Database: the record declares no `[KeyField]`, so `UpdateSql`, `DeleteSql` and their writers are not emitted. |
| `BDB006` | Database: the record declares no `[Table]`, so the statements use the record name as the table. |
| `BDB007` | Database: every field is a key, so there is nothing to update and `UpdateSql` is not emitted. |

Fields that a format cannot map are skipped, so a record can carry fields used only by some of the
formats. For example, a field without `Width` is ignored by the fixed-width generator, and a field
without `Index` is ignored by the CSV generator.

See the [file format guides](file-formats.md) for the hand-written adapters that the generated
delegates drive, and the [package reference](../reference/packages.md) for the full package list.
