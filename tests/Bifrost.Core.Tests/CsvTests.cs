using System.Text;

using Bifrost;

using Bifrost.Csv;

using TUnit.Core;

namespace Bifrost.Core.Tests;

/// <summary>
/// Tests du module CSV : le reader Span-first (en-tête, SkipLines, reprise par curseur,
/// séparateur personnalisé, types), le writer (en-tête unique, chunks multiples, round-trip),
/// et les gardes de construction.
/// </summary>
public class CsvTests
{
    record Row(int Id, string Name);

    [Test]
    public async Task Reader_Skips_Header_And_Maps_Rows()
    {
        await using var reader = new SepCsvReader<Row>(
            Csv("id,name\n1,alice\n2,bob\n"),
            new CsvSpec(),
            new CsvRowFunc<Row>((CsvRow row) => new Row(row.Parse<int>(0), row.GetString(1))));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        Row? second = await reader.ReadAsync(CancellationToken.None);
        Row? end = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first).IsNotNull();
        await Assert.That(first!.Id).IsEqualTo(1);
        await Assert.That(first!.Name).IsEqualTo("alice");
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(end).IsNull();
        // Lignes physiques consommées : en-tête + deux lignes de données, compte en fin exclusive.
        await Assert.That(reader.LinesRead).IsEqualTo(4);
    }

    [Test]
    public async Task Reader_SkipLines_Skips_Data_Rows()
    {
        await using var reader = new SepCsvReader<Row>(
            Csv("id,name\n1,alice\n2,bob\n3,carol\n"),
            new CsvSpec(),
            new CsvRowFunc<Row>((CsvRow row) => new Row(row.Parse<int>(0), row.GetString(1))),
            new CsvReaderOptions { SkipLines = 1 });

        Row? first = await reader.ReadAsync(CancellationToken.None);
        Row? second = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first!.Id).IsEqualTo(2);
        await Assert.That(first!.Name).IsEqualTo("bob");
        await Assert.That(second!.Id).IsEqualTo(3);
    }

    [Test]
    public async Task Reader_Without_Header_Maps_The_First_Line()
    {
        await using var reader = new SepCsvReader<Row>(
            Csv("1,alice\n2,bob\n"),
            new CsvSpec(),
            new CsvRowFunc<Row>((CsvRow row) => new Row(row.Parse<int>(0), row.GetString(1))),
            new CsvReaderOptions { HasHeader = false });

        Row? first = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first!.Id).IsEqualTo(1);
        await Assert.That(reader.LinesRead).IsEqualTo(2);
    }

    [Test]
    public async Task Reader_Saves_And_Restores_The_Cursor()
    {
        const string Source = "id,name\n1,alice\n2,bob\n3,carol\n";
        ExecutionContext context = new();

        await using (var reader = new SepCsvReader<Row>(
            Csv(Source),
            new CsvSpec(),
            new CsvRowFunc<Row>((CsvRow row) => new Row(row.Parse<int>(0), row.GetString(1)))))
        {
            Row? first = await reader.ReadAsync(CancellationToken.None);
            await Assert.That(first!.Id).IsEqualTo(1);
            reader.Save(context);
        }

        // Le curseur porte la ligne de fin exclusive de la dernière ligne consommée.
        await Assert.That(context.GetAsLong(SepCsvReader<Row>.LineCursorKey)).IsEqualTo(3);

        await using var resumed = new SepCsvReader<Row>(
            Csv(Source),
            new CsvSpec(),
            new CsvRowFunc<Row>((CsvRow row) => new Row(row.Parse<int>(0), row.GetString(1))));
        resumed.Restore(context);

        // La ligne qui démarre exactement au curseur n'était pas consommée : elle est mappée.
        Row? second = await resumed.ReadAsync(CancellationToken.None);
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(resumed.LinesRead).IsEqualTo(4);
    }

    [Test]
    public async Task Reader_Honours_A_Custom_Separator()
    {
        await using var reader = new SepCsvReader<Row>(
            Csv("id;name\n1;alice\n"),
            new CsvSpec { Separator = ';', Culture = System.Globalization.CultureInfo.InvariantCulture },
            new CsvRowFunc<Row>((CsvRow row) => new Row(row.Parse<int>(0), row.GetString(1))));

        Row? row = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(row!.Id).IsEqualTo(1);
        await Assert.That(row!.Name).IsEqualTo("alice");
    }

    [Test]
    public async Task Reader_Column_Count_And_TryParse_Are_Visible()
    {
        await using var reader = new SepCsvReader<int>(
            Csv("id,amount\n1,\"12,5\"\n7,8\n"),
            new CsvSpec(),
            new CsvRowFunc<int>((CsvRow row) =>
            {
                if (row.ColCount < 2)
                {
                    return 0;
                }

                return row.TryParse<int>(0, out int id) ? id : -1;
            }));

        int first = await reader.ReadAsync(CancellationToken.None);
        int second = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first).IsEqualTo(1);
        await Assert.That(second).IsEqualTo(7);
    }

    [Test]
    public async Task Writer_Writes_Header_And_Every_Chunk()
    {
        MemoryStream output = new();

        await using (var writer = new SepCsvWriter<Row>(
            output,
            new CsvSpec(),
            new CsvRowAction<Row>((CsvWriterRow row, Row item) =>
            {
                row.Format(0, item.Id);
                row.Set(1, item.Name);
            }),
            new CsvWriterOptions { Header = "id,name" }))
        {
            await writer.WriteAsync(new Row[] { new(1, "alice"), new(2, "bob") }.AsMemory(), CancellationToken.None);
            await writer.WriteAsync(new Row[] { new(3, "carol") }.AsMemory(), CancellationToken.None);
        }

        // L'en-tête est écrit une seule fois, avant la première ligne de données.
        // L'encoder StreamWriter émet le BOM UTF-8 en tête de flux.
        // L'en-tête est écrit une seule fois, avant la première ligne de données.
        // L'encoder StreamWriter émet le BOM UTF-8 et Sep termine chaque ligne par CRLF.
        string text = Encoding.UTF8.GetString(output.ToArray());
        await Assert.That(text).IsEqualTo("\uFEFFid,name\r\n1,alice\r\n2,bob\r\n3,carol\r\n");
    }

    [Test]
    public async Task Writer_Round_Trips_A_Custom_Separator_Without_Header()
    {
        MemoryStream output = new();

        await using (var writer = new SepCsvWriter<Row>(
            output,
            new CsvSpec { Separator = ';' },
            new CsvRowAction<Row>((CsvWriterRow row, Row item) =>
            {
                row.Set(0, item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                row.Set(1, item.Name);
            }),
            new CsvWriterOptions { WriteHeader = false }))
        {
            await writer.WriteAsync(new Row[] { new(1, "alice"), new(2, "bob") }.AsMemory(), CancellationToken.None);
        }

        await using var reader = new SepCsvReader<Row>(
            new MemoryStream(output.ToArray()),
            new CsvSpec { Separator = ';' },
            new CsvRowFunc<Row>((CsvRow row) => new Row(row.Parse<int>(0), row.GetString(1))),
            new CsvReaderOptions { HasHeader = false });

        Row? first = await reader.ReadAsync(CancellationToken.None);
        Row? second = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first!.Id).IsEqualTo(1);
        await Assert.That(first!.Name).IsEqualTo("alice");
        await Assert.That(second!.Id).IsEqualTo(2);
    }

    [Test]
    public async Task Writer_Empty_Chunk_Is_A_No_Op()
    {
        MemoryStream output = new();
        await using var writer = new SepCsvWriter<Row>(
            output,
            new CsvSpec(),
            new CsvRowAction<Row>((CsvWriterRow row, Row item) => row.Set(0, item.Name)));

        await writer.WriteAsync(ReadOnlyMemory<Row>.Empty, CancellationToken.None);

        await Assert.That(output.Length).IsEqualTo(0);
    }

    [Test]
    public Task Reader_Requires_Stream_Spec_And_Mapper()
    {
        CsvRowFunc<Row> mapper = new CsvRowFunc<Row>((CsvRow row) => new Row(0, row.GetString(0)));
        AssertThrows<ArgumentNullException>(() => new SepCsvReader<Row>(null!, new CsvSpec(), mapper));
        AssertThrows<ArgumentNullException>(() => new SepCsvReader<Row>(Csv("x"), null!, mapper));
        AssertThrows<ArgumentNullException>(() => new SepCsvReader<Row>(Csv("x"), new CsvSpec(), null!));
        return Task.CompletedTask;
    }

    [Test]
    public Task Writer_Requires_Stream_Spec_And_Action()
    {
        CsvRowAction<Row> action = new CsvRowAction<Row>((CsvWriterRow row, Row item) => row.Set(0, item.Name));
        AssertThrows<ArgumentNullException>(() => new SepCsvWriter<Row>(null!, new CsvSpec(), action));
        AssertThrows<ArgumentNullException>(() => new SepCsvWriter<Row>(new MemoryStream(), null!, action));
        AssertThrows<ArgumentNullException>(() => new SepCsvWriter<Row>(new MemoryStream(), new CsvSpec(), null!));
        return Task.CompletedTask;
    }

    [Test]
    public async Task Reader_Sync_Dispose_Closes_The_Reader_And_The_Stream()
    {
        MemoryStream source = Csv("id,name\n1,alice\n2,bob\n");
        var reader = new SepCsvReader<Row>(
            source,
            new CsvSpec(),
            new CsvRowFunc<Row>((CsvRow row) => new Row(row.Parse<int>(0), row.GetString(1))));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(first!.Id).IsEqualTo(1);

        reader.Dispose();
        // Le second appel est un no-op : la garde _disposed protège la double fermeture.
        reader.Dispose();

        // Un reader fermé refuse de lire : les lignes tamponnées ne sont pas servies.
        AssertThrows<ObjectDisposedException>(
            () => reader.ReadAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult());
        AssertThrows<ObjectDisposedException>(() => source.ReadByte());
    }

    [Test]
    public async Task Reader_Restarts_The_Seekable_Stream_On_Restore()
    {
        const string Source = "id,name\n1,alice\n2,bob\n3,carol\n";
        ExecutionContext context = new();

        await using var reader = new SepCsvReader<Row>(
            Csv(Source),
            new CsvSpec(),
            new CsvRowFunc<Row>((CsvRow row) => new Row(row.Parse<int>(0), row.GetString(1))));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        reader.Save(context);
        await Assert.That(reader.LinesRead).IsEqualTo(3);

        // Restore rembobine le flux et rejoue les lignes jusqu'au curseur sans mapper.
        reader.Restore(context);

        Row? second = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(reader.LinesRead).IsEqualTo(4);
    }

    [Test]
    public async Task Writer_Sync_Dispose_Flushes_The_Rows_And_Is_Idempotent()
    {
        OpenStream target = new();
        var writer = new SepCsvWriter<Row>(
            target,
            new CsvSpec(),
            new CsvRowAction<Row>((CsvWriterRow row, Row item) =>
            {
                row.Format(0, item.Id);
                row.Set(1, item.Name);
            }),
            new CsvWriterOptions { Header = "id,name" });

        await writer.WriteAsync(new Row[] { new(1, "alice"), new(2, "bob") }.AsMemory(), CancellationToken.None);
        writer.Dispose();
        writer.Dispose();

        // Un writer fermé refuse d'écrire : le fichier est finalisé.
        AssertThrows<ObjectDisposedException>(
            () => writer.WriteAsync(new Row[] { new(3, "carol") }.AsMemory(), CancellationToken.None).AsTask().GetAwaiter().GetResult());

        string text = Encoding.UTF8.GetString(target.Inner.ToArray());
        await Assert.That(text).IsEqualTo("\uFEFFid,name\r\n1,alice\r\n2,bob\r\n");
    }

    /// <summary>Flux qui ignore sa propre fermeture : permet de lire les octets écrits après Dispose.</summary>
    sealed class OpenStream : Stream
    {
        public MemoryStream Inner { get; } = new();

        public override bool CanRead => Inner.CanRead;
        public override bool CanSeek => Inner.CanSeek;
        public override bool CanWrite => Inner.CanWrite;
        public override long Length => Inner.Length;

        public override long Position
        {
            get => Inner.Position;
            set => Inner.Position = value;
        }

        public override void Flush() => Inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => Inner.Read(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => Inner.Seek(offset, origin);

        public override void SetLength(long value) => Inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count) => Inner.Write(buffer, offset, count);

        protected override void Dispose(bool disposing)
        {
            // Volontaire : le writer ferme le flux, les octets restent lisibles pour l'assertion.
            Inner.Flush();
        }
    }

    static MemoryStream Csv(string content) => new(Encoding.UTF8.GetBytes(content));

    /// <summary>Utilitaire de garde : la suite n'utilise pas l'API Throws de TUnit.</summary>
    static void AssertThrows<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        Assert.Fail($"Attendu {typeof(TException).Name}, aucune exception levée.");
    }
}
