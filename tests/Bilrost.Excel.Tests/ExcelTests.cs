using Bifrost.Excel;

namespace Bifrost.Excel.Tests;

/// <summary>
/// Excel module tests: writing a sheet (one header, appended chunks), streaming rows as
/// dictionaries, skipping rows, reading without a header, resuming from the row cursor,
/// and construction guards.
/// </summary>
public class ExcelTests
{
    record Row(int Id, string Name);

    /// <summary>Maps a header-based row (MiniExcel returns numbers as doubles).</summary>
    static Row ToRow(IDictionary<string, object?> row) =>
        new(Convert.ToInt32(row["Id"]), row["Name"]?.ToString() ?? string.Empty);

    /// <summary>Maps a headerless row, where columns are indexed by letter.</summary>
    static Row ToColumnRow(IDictionary<string, object?> row) =>
        new(Convert.ToInt32(row["A"]), row["B"]?.ToString() ?? string.Empty);

    /// <summary>
    /// Writes chunks to a sheet and returns the XLSX bytes. The writer disposes the stream,
    /// so the bytes are captured before leaving the using block.
    /// </summary>
    static async Task<byte[]> WriteBytes(params Row[][] chunks)
    {
        MemoryStream output = new();
        await using (var writer = new MiniExcelItemWriter<Row>(output, "Bifrost", new MiniExcelWriterOptions { Overwrite = true }))
        {
            foreach (Row[] chunk in chunks)
            {
                await writer.WriteAsync(chunk.AsMemory(), CancellationToken.None);
            }

            return output.ToArray();
        }
    }

    [Test]
    public async Task Writer_Then_Reader_Round_Trip_The_Sheet()
    {
        byte[] bytes = await WriteBytes(
            new Row[] { new(1, "alice"), new(2, "bob") },
            new Row[] { new(3, "carol") });

        await Assert.That(bytes.Length).IsGreaterThan(0);

        await using var reader = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        Row? second = await reader.ReadAsync(CancellationToken.None);
        Row? third = await reader.ReadAsync(CancellationToken.None);
        Row? end = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first!.Id).IsEqualTo(1);
        await Assert.That(first!.Name).IsEqualTo("alice");
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(third!.Id).IsEqualTo(3);
        await Assert.That(third!.Name).IsEqualTo("carol");
        await Assert.That(end).IsNull();
        await Assert.That(reader.RowsRead).IsEqualTo(3);
    }

    [Test]
    public async Task Reader_SkipRows_Skips_Data_Rows()
    {
        byte[] bytes = await WriteBytes(new Row[] { new(1, "alice"), new(2, "bob"), new(3, "carol") });

        await using var reader = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow),
            new MiniExcelReaderOptions { SkipRows = 1 });

        Row? first = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first!.Id).IsEqualTo(2);
        await Assert.That(reader.RowsRead).IsEqualTo(2);
    }

    [Test]
    public async Task Reader_Without_Title_Keys_Columns_By_Letter()
    {
        MemoryStream output = new();

        await using (var writer = new MiniExcelItemWriter<Row>(output, "Bifrost", new MiniExcelWriterOptions { WriteHeader = false }))
        {
            await writer.WriteAsync(new Row[] { new(1, "alice") }.AsMemory(), CancellationToken.None);
            byte[] bytes = output.ToArray();

            await using var reader = new MiniExcelItemReader<Row>(
                new MemoryStream(bytes),
                "Bifrost",
                new Func<IDictionary<string, object?>, Row>(ToColumnRow),
                new MiniExcelReaderOptions { HasTitle = false });

            Row? first = await reader.ReadAsync(CancellationToken.None);

            await Assert.That(first!.Id).IsEqualTo(1);
            await Assert.That(first!.Name).IsEqualTo("alice");
        }
    }

    [Test]
    public async Task Reader_Saves_And_Restores_The_Row_Cursor()
    {
        byte[] bytes = await WriteBytes(new Row[] { new(1, "alice"), new(2, "bob"), new(3, "carol") });
        ExecutionContext context = new();

        await using (var reader = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow)))
        {
            Row? first = await reader.ReadAsync(CancellationToken.None);
            await Assert.That(first!.Id).IsEqualTo(1);
            reader.Save(context);
        }

        await Assert.That(context.GetAsLong(MiniExcelItemReader<Row>.RowCursorKey)).IsEqualTo(1);

        await using var resumed = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow));
        resumed.Restore(context);

        Row? second = await resumed.ReadAsync(CancellationToken.None);
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(resumed.RowsRead).IsEqualTo(2);
    }

    [Test]
    public async Task Writer_Appends_Chunks_And_Skips_The_Empty_One()
    {
        byte[] bytes = await WriteBytes(
            new Row[] { new(1, "alice") },
            new Row[0],
            new Row[] { new(2, "bob") });

        await using var reader = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        Row? second = await reader.ReadAsync(CancellationToken.None);
        Row? end = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first!.Id).IsEqualTo(1);
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(end).IsNull();
    }

    [Test]
    public async Task Writer_Empty_Chunk_Writes_Nothing()
    {
        MemoryStream output = new();
        await using var writer = new MiniExcelItemWriter<Row>(output, "Bifrost");

        await writer.WriteAsync(ReadOnlyMemory<Row>.Empty, CancellationToken.None);

        await Assert.That(output.Length).IsEqualTo(0);
    }

    [Test]
    public Task Reader_Requires_Stream_And_Mapper()
    {
        Func<IDictionary<string, object?>, Row> map = new Func<IDictionary<string, object?>, Row>(ToRow);

        AssertThrows<ArgumentNullException>(() => new MiniExcelItemReader<Row>(null!, "Bifrost", map));
        AssertThrows<ArgumentNullException>(() => new MiniExcelItemReader<Row>(new MemoryStream(), "Bifrost", null!));
        // The sheet name is not validated at construction: null and "" both select the first sheet.
        _ = new MiniExcelItemReader<Row>(new MemoryStream(), null!, map);
        return Task.CompletedTask;
    }

    [Test]
    public async Task Writer_Rejects_An_Empty_Sheet_Name()
    {
        MemoryStream output = new();
        await using var writer = new MiniExcelItemWriter<Row>(output, "");

        AssertThrows<ArgumentException>(() => writer.WriteAsync(new Row[] { new(1, "alice") }.AsMemory(), CancellationToken.None).AsTask().GetAwaiter().GetResult());
    }

    [Test]
    public Task Writer_Requires_A_Stream()
    {
        AssertThrows<ArgumentNullException>(() => new MiniExcelItemWriter<Row>(null!, "Bifrost"));
        return Task.CompletedTask;
    }

    [Test]
    public async Task Reader_Sync_Dispose_Closes_The_Enumerator_And_The_Stream()
    {
        byte[] bytes = await WriteBytes(new Row[] { new(1, "alice"), new(2, "bob") });
        MemoryStream source = new(bytes);
        var reader = new MiniExcelItemReader<Row>(source, "Bifrost", new Func<IDictionary<string, object?>, Row>(ToRow));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(first!.Id).IsEqualTo(1);

        reader.Dispose();
        // The second call is a no-op: the _disposed guard prevents double disposal.
        reader.Dispose();

        // A closed reader refuses to read; the enumerator is closed.
        AssertThrows<ObjectDisposedException>(
            () => reader.ReadAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult());
        AssertThrows<ObjectDisposedException>(() => source.ReadByte());
    }

    [Test]
    public async Task Reader_Restarts_The_Seekable_Stream_On_Restore()
    {
        byte[] bytes = await WriteBytes(new Row[] { new(1, "alice"), new(2, "bob"), new(3, "carol") });
        ExecutionContext context = new();

        await using var reader = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(first!.Id).IsEqualTo(1);
        reader.Save(context);
        await Assert.That(reader.RowsRead).IsEqualTo(1);

        // Restore rewinds the stream and replays headed rows up to the cursor without mapping.
        reader.Restore(context);

        Row? second = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(reader.RowsRead).IsEqualTo(2);
    }

    [Test]
    public async Task Writer_Sync_Dispose_Writes_The_Sheet_And_Is_Idempotent()
    {
        OpenStream target = new();
        var writer = new MiniExcelItemWriter<Row>(target, "Bifrost", new MiniExcelWriterOptions { Overwrite = true });

        await writer.WriteAsync(new Row[] { new(1, "alice"), new(2, "bob") }.AsMemory(), CancellationToken.None);
        writer.Dispose();
        writer.Dispose();

        // A closed writer rejects writes because the sheet has been finalized.
        AssertThrows<ObjectDisposedException>(
            () => writer.WriteAsync(new Row[] { new(3, "carol") }.AsMemory(), CancellationToken.None).AsTask().GetAwaiter().GetResult());

        byte[] bytes = target.Inner.ToArray();
        await Assert.That(bytes.Length).IsGreaterThan(0);

        await using var reader = new MiniExcelItemReader<Row>(
            new MemoryStream(bytes),
            "Bifrost",
            new Func<IDictionary<string, object?>, Row>(ToRow));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        Row? second = await reader.ReadAsync(CancellationToken.None);
        Row? end = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first!.Id).IsEqualTo(1);
        await Assert.That(second!.Id).IsEqualTo(2);
        await Assert.That(end).IsNull();
    }

    /// <summary>A stream that ignores its own disposal so written bytes remain readable afterward.</summary>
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
            // Intentional: the writer closes the stream, but the bytes remain readable for the assertion.
            Inner.Flush();
        }
    }

    /// <summary>Guard helper: this test suite does not use TUnit's Throws API.</summary>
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