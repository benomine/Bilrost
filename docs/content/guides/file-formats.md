# File formats

File adapters implement Bilrost's item reader/writer contracts, so they fit into the same
chunk-oriented steps as database or application-specific adapters. A reader maps a source row to an
application item; a processor can validate or transform it; a writer receives the completed chunk.
Install only the format package the job needs:

| Package | Format | Underlying library |
|---|---|---|
| `Bilrost.Csv` | Delimited text such as CSV or TSV | [Sep](https://github.com/nietras/Sep) ([NuGet](https://www.nuget.org/packages/Sep)) |
| `Bilrost.Excel` | Excel `.xlsx` workbooks | [MiniExcel](https://github.com/mini-software/MiniExcel) ([NuGet](https://www.nuget.org/packages/MiniExcel)) |
| `Bilrost.FixedWidth` | Fixed-width text records | Built into the Bilrost adapter package |

```shell
dotnet add package Bilrost.Csv
dotnet add package Bilrost.Excel
dotnet add package Bilrost.FixedWidth
```

The commands are alternatives; add the package for the format used by your job. See the
[complete package reference](../reference/packages.md) for the other Bilrost packages.

The delegates below are written by hand. When the record carries `[Field]` attributes, the
[source generators](mapping-attributes.md) emit the same mappers, the fixed-width layout, and the
database parameters from the attributes.

The examples use this simple item model:

```csharp
public sealed record Order(int Id, string Customer, decimal Total);
```

## CSV and other delimited text

`Bilrost.Csv` provides `SepCsvReader<T>` and `SepCsvWriter<T>`. Configure the delimiter and culture
with `CsvSpec`; the default delimiter is a comma and the default culture is invariant. Set the
delimiter to `'\t'` for TSV or to another character when the source uses a different convention.

The row mapper reads columns by index. The default reader option treats the first row as a header
and consumes it rather than passing it to the mapper:

```csharp
using System.Globalization;
using System.IO;
using System.Text;
using Bilrost.Csv;

var csvSpec = new CsvSpec
{
    Separator = ',',
    Culture = CultureInfo.InvariantCulture
};

var reader = new SepCsvReader<Order>(
    File.OpenRead("orders.csv"),
    csvSpec,
    row => new Order(
        row.Parse<int>(0),
        row.GetString(1),
        row.Parse<decimal>(2)),
    new CsvReaderOptions
    {
        HasHeader = true,
        SkipLines = 0,
        Encoding = Encoding.UTF8
    });
```

`CsvRow` exposes `ColCount`, a span indexer, `GetString`, `Parse<T>`, and `TryParse<T>`. Use
`Parse<T>`/`TryParse<T>` for span-parsable values such as numbers; `GetString` allocates a string.
The mapper is synchronous because `CsvRow` is a `ref struct`; map the row immediately and return an
application item rather than storing the row or a column span.

To write items, map each item into a `CsvWriterRow`. The writer emits its configured header once and
flushes each Bilrost chunk to the stream:

```csharp
using System.Text;
using Bilrost.Csv;

var writer = new SepCsvWriter<Order>(
    File.Create("orders-out.csv"),
    csvSpec,
    (row, order) =>
    {
        row.Format(0, order.Id);
        row.Set(1, order.Customer);
        row.Format(2, order.Total, "F2");
    },
    new CsvWriterOptions
    {
        WriteHeader = true,
        Header = "Id,Customer,Total",
        Encoding = Encoding.UTF8
    });
```

`CsvWriterRow.Set` writes strings or spans, while `Format` writes values implementing
`ISpanFormattable`. `Header` is a delimited list of column names and is used when `WriteHeader` is
enabled. `CsvReaderOptions` and `CsvWriterOptions` default to UTF-8 and a 64,000-character buffer;
the reader also supports `HasHeader` and `SkipLines`, and the writer supports `WriteHeader` and
`Header`.

The CSV reader saves its cursor as a physical source-line position. On restart it replays the input
from the beginning and skips already consumed lines, so the input stream must be seekable for
checkpoint restoration. Keep the source file stable between attempts: a changed file can no longer
be replayed against the saved cursor.

## Excel workbooks

`Bilrost.Excel` reads and writes `.xlsx` files through MiniExcel. The reader selects a worksheet and
maps each row dictionary to your item type. By default, the first row supplies dictionary keys
(column titles); cell values may be numeric/date objects as well as strings, so convert them to the
types your model expects.

```csharp
using System;
using System.Globalization;
using System.IO;
using Bilrost.Excel;

var reader = new MiniExcelItemReader<Order>(
    File.OpenRead("orders.xlsx"),
    "Orders",
    row => new Order(
        Convert.ToInt32(
            row["OrderId"] ?? throw new FormatException("OrderId is required."),
            CultureInfo.InvariantCulture),
        Convert.ToString(row["Customer"], CultureInfo.InvariantCulture)
            ?? throw new FormatException("Customer is required."),
        Convert.ToDecimal(
            row["Total"] ?? throw new FormatException("Total is required."),
            CultureInfo.InvariantCulture)),
    new MiniExcelReaderOptions
    {
        HasTitle = true,
        SkipRows = 0
    });
```

An empty `sheetName` selects the first worksheet. `HasTitle` defaults to `true`; set it to `false`
when the sheet has no title row. `SkipRows` skips data rows at the start of the selected sheet.
The adapter streams rows through MiniExcel's asynchronous query rather than materializing the whole
worksheet. It stores a data-row cursor for restart; replay requires a seekable input stream and the
same workbook contents.

The writer serializes each item through MiniExcel. The first non-empty chunk creates the workbook
sheet; later chunks are inserted into that sheet:

```csharp
using System.IO;
using Bilrost.Excel;

var output = new FileStream(
    "orders-out.xlsx",
    FileMode.Create,
    FileAccess.ReadWrite,
    FileShare.None);

var writer = new MiniExcelItemWriter<Order>(
    output,
    "Orders",
    new MiniExcelWriterOptions
    {
        CreateSheet = true,
        WriteHeader = true,
        Overwrite = false
    });
```

`WriteHeader` applies when the sheet is first created and defaults to `true`. `CreateSheet` also
defaults to `true`; set it to `false` only when writing into an existing workbook/sheet.
`Overwrite` defaults to `false` and controls whether later chunks replace the target sheet instead
of being inserted. An empty chunk produces no output. The writer owns and disposes its stream.

**Upstream credit:** Bilrost's adapter uses
[MiniExcel](https://github.com/mini-software/MiniExcel) ([NuGet package](https://www.nuget.org/packages/MiniExcel)).
The MiniExcel GitHub repository is archived and points to
[Luovell](https://github.com/mini-software/Luovell) for active development. Bilrost currently
integrates the MiniExcel package; Luovell is not the adapter's dependency.

## Fixed-width records

`Bilrost.FixedWidth` describes record layouts using zero-based character offsets. Each
`FixedWidthColumn` has a `Start` and `Length`; the `FixedWidthColumnSet` orders columns by start,
rejects overlaps, and reports the total record width. Gaps between columns are allowed. Column
indexes used by `GetField` are ordinals in that ordered set, not character offsets.

This example describes an 8-character identifier, a 20-character customer name, and a 10-character
amount:

```csharp
using System;
using System.Globalization;
using System.IO;
using Bilrost.FixedWidth;

var columns = new FixedWidthColumnSet(new[]
{
    new FixedWidthColumn(start: 0, length: 8, padWithZeros: true),
    new FixedWidthColumn(start: 8, length: 20),
    new FixedWidthColumn(start: 28, length: 10, padWithZeros: true)
});

Func<FixedWidthLine, Order> mapOrder = line => new Order(
    int.Parse(line.GetField(0), CultureInfo.InvariantCulture),
    line.GetString(1),
    decimal.Parse(line.GetField(2), CultureInfo.InvariantCulture));

var reader = new FixedWidthItemReader<Order>(
    File.OpenRead("orders.txt"),
    columns,
    mapOrder,
    new FixedWidthReaderOptions
    {
        FixedLineWidth = columns.TotalWidth,
        SkipLines = 0
    });
```

`FixedWidthLine.GetField` returns a span over the record; `GetString` creates a string and
`Raw` exposes the whole record. Columns trim leading/trailing spaces and tabs by default. The
reader's `FixedLineWidth` defaults to `0`, which reads records split by line terminators using the
column-set width as the cap. Set it to the expected record width to read that exact number of
characters per record. `SkipLines` can skip preamble lines. Reader encoding defaults to UTF-8
without a byte-order mark.

For output, the writer pre-fills each record with the configured padding character. The callback
copies each formatted value into its field; zero-padded columns replace leading padding with `0`.
Make sure each value fits its field before copying:

```csharp
using System;
using System.Globalization;
using System.IO;
using Bilrost.FixedWidth;

var fixedWriter = new FixedWidthItemWriter<Order>(
    File.Create("orders-out.txt"),
    columns,
    (line, order) =>
    {
        var id = order.Id.ToString(CultureInfo.InvariantCulture);
        if (id.Length > 8)
            throw new FormatException("Order ID exceeds its 8-character field.");
        id.AsSpan().CopyTo(line.Slice(8 - id.Length, id.Length));

        if (order.Customer.Length > 20)
            throw new FormatException("Customer exceeds its 20-character field.");
        order.Customer.AsSpan().CopyTo(line.Slice(8, 20));

        var total = order.Total.ToString("F2", CultureInfo.InvariantCulture);
        if (total.Length > 10)
            throw new FormatException("Total exceeds its 10-character field.");
        total.AsSpan().CopyTo(line.Slice(38 - total.Length, total.Length));
    },
    new FixedWidthWriterOptions
    {
        TrimTrailing = false,
        NewLine = "\r\n"
    });
```

`FixedWidthWriterOptions` also supports a `Header`, a custom `PaddingChar`, and an output
`Encoding`; the defaults are no header, spaces, and UTF-8 without a byte-order mark. Trailing
padding is trimmed by default, so set `TrimTrailing = false` when every record must retain its full
declared width. The writer is suitable for chunk output, but the fixed-width reader does not expose
a save/restore cursor for restart checkpoints.

## Streams and step integration

All three adapters are `IItemReader<T>`/`IItemWriter<T>` implementations and can be supplied to
the corresponding `.Reader(...)` and `.Writer(...)` calls on a Bilrost chunk step. Their adapters
own the streams passed to them and dispose those streams when the adapter is disposed; open a fresh
stream for each run and do not use it after disposal.

| Reader | Restart cursor | Input requirement for replay |
|---|---|---|
| `SepCsvReader<T>` | Physical source line | Seekable stream containing the same file |
| `MiniExcelItemReader<T>` | Data row in the selected sheet | Seekable stream containing the same workbook |
| `FixedWidthItemReader<T>` | No adapter cursor exposed | No built-in save/restore replay |
