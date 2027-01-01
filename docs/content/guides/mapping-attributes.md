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
| `Format` | Parse and format pattern, such as `dd/MM/yyyy`. Unset means the invariant pattern. The pattern follows the field type: date, time, timespan, numeric, GUID, or enum specifiers. |
| `Width` | Fixed-width column width in characters. Zero means the field is not fixed-width. |
| `WriteOnly` | The field is written to the sink and never read from the source. |
| `ReadOnly` | The field is read from the source and never written to the sink. |

The attribute arguments are compile-time constants, so they must be literals. `Index` and `Width` drive
the layout; `Column`, `DbType` and `Format` drive the database binding; `Format` also drives the text
parsing and rendering, so the same pattern reads and writes the field.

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

## Diagnostics

Each generator reports a warning when the attributes cannot form a layout for its format, so the gap
shows up in the build log instead of as a missing member:

| Code | Meaning |
|---|---|
| `BCSV001`..`BCSV005` | CSV: record not partial, nested record, missing `Index`, field not assignable, field type not supported. |
| `BFWD001`..`BFWD006` | Fixed-width: record not partial, nested record, missing `Index`, missing `Width`, field not assignable, field type not supported. |
| `BXLS001`..`BXLS004` | Excel: record not partial, nested record, field not assignable, field type not supported. |
| `BDB001`..`BDB004` | Database: record not partial, nested record, missing `Index`, field type not supported. |

Fields that a format cannot map are skipped, so a record can carry fields used only by some of the
formats. For example, a field without `Width` is ignored by the fixed-width generator, and a field
without `Index` is ignored by the CSV generator.

See the [file format guides](file-formats.md) for the hand-written adapters that the generated
delegates drive, and the [package reference](../reference/packages.md) for the full package list.
