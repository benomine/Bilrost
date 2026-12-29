using System.Text;

using Bifrost;
using Bifrost.Items;

using Microsoft.Data.Sqlite;

using TUnit.Core;

namespace Bifrost.Core.Tests;

/// <summary>
/// Tests de la voie items : lecteur/écrivain de fichiers plats (buffers rendus, refill,
/// en-tête/pied de page, reprise sur curseur), mappers de records (délimité et tokenisé
/// avec quotes), reader paginé par clé (keyset) et writer SQL paramétré, sur SQLite.
/// </summary>
[NotInParallel]
public class ItemReaderWriterTests
{
    record Row(int Id, string Name);

    // ---------- FlatFileItemReader ----------

    [Test]
    public async Task FlatFileReader_Reads_Lines_After_The_Header()
    {
        const string content = "id,name\n1,alice\n2,bob\n3,carol\n";
        await using var reader = NewReader(content);

        List<Row> rows = await ReadAllAsync(reader);

        await Assert.That(rows.Count).IsEqualTo(3);
        await Assert.That(rows[0]).IsEqualTo(new Row(1, "alice"));
        await Assert.That(rows[^1]).IsEqualTo(new Row(3, "carol"));
        // En-tête + 3 lignes : la ligne vide terminale n'est pas consommée.
        await Assert.That(reader.LinesRead).IsEqualTo(4);
    }

    [Test]
    public async Task FlatFileReader_Skips_Multiple_Header_Lines()
    {
        const string content = "# comment\nid,name\n1,alice\n2,bob\n";
        await using var reader = NewReader(content, new FlatFileReaderOptions { SkipHeaderLines = 2 });

        List<Row> rows = await ReadAllAsync(reader);

        await Assert.That(rows.Count).IsEqualTo(2);
        await Assert.That(rows[0]).IsEqualTo(new Row(1, "alice"));
    }

    [Test]
    public async Task FlatFileReader_Skips_The_Final_Line_As_Footer()
    {
        const string content = "id,name\n1,alice\n2,bob\nEOF:1\n";
        await using var reader = NewReader(content, new FlatFileReaderOptions { SkipFooter = true });

        List<Row> rows = await ReadAllAsync(reader);

        await Assert.That(rows.Count).IsEqualTo(2);
        await Assert.That(rows[^1]).IsEqualTo(new Row(2, "bob"));
    }

    [Test]
    public async Task FlatFileReader_Trims_The_Carriage_Return_Of_Crlf_Lines()
    {
        const string content = "id,name\r\n1,alice\r\n2,bob\r\n";
        await using var reader = NewReader(content);

        List<Row> rows = await ReadAllAsync(reader);

        await Assert.That(rows.Count).IsEqualTo(2);
        await Assert.That(rows[0].Name).IsEqualTo("alice");
    }

    [Test]
    public async Task FlatFileReader_Refills_The_Buffer_Across_Lines()
    {
        // 2000 lignes de ~40 octets : au-delà du buffer de 64 000, le refill compacte
        // la queue non consommée, ce qui couvre le chemin tail/copy de FillAsync.
        var builder = new StringBuilder("id,name\n");
        for (int i = 1; i <= 2000; i++)
        {
            builder.Append(i).Append(",name-").Append(i).Append('\n');
        }

        await using var reader = NewReader(builder.ToString());

        List<Row> rows = await ReadAllAsync(reader);

        await Assert.That(rows.Count).IsEqualTo(2000);
        await Assert.That(rows[^1]).IsEqualTo(new Row(2000, "name-2000"));
    }

    [Test]
    public async Task FlatFileReader_Grows_The_Buffer_For_A_Long_Record()
    {
        string longName = new('x', 4000);
        string content = $"id,name\n1,{longName}\n2,bob\n";
        await using var reader = NewReader(content, new FlatFileReaderOptions { BufferSize = 1024 });

        List<Row> rows = await ReadAllAsync(reader);

        await Assert.That(rows.Count).IsEqualTo(2);
        await Assert.That(rows[0].Name.Length).IsEqualTo(4000);
        await Assert.That(rows[1]).IsEqualTo(new Row(2, "bob"));
    }

    [Test]
    public async Task FlatFileReader_Resumes_From_The_Persisted_Line_Cursor()
    {
        const string content = "id,name\n1,alice\n2,bob\n3,carol\n";
        ExecutionContext context = new();

        await using (var first = NewReader(content))
        {
            await first.ReadAsync(CancellationToken.None);
            await first.ReadAsync(CancellationToken.None);
            first.Save(context);
            await Assert.That(context.GetAsLong(FlatFileItemReader<Row>.LineCursorKey)).IsEqualTo(3);
        }

        await using var resumed = NewReader(content);
        resumed.Restore(context);

        Row? next = await resumed.ReadAsync(CancellationToken.None);

        await Assert.That(next).IsEqualTo(new Row(3, "carol"));
        await Assert.That((await resumed.ReadAsync(CancellationToken.None))).IsNull();
        await Assert.That(resumed.LinesRead).IsEqualTo(4);
    }

    [Test]
    public async Task FlatFileReader_Rejects_Missing_Arguments()
    {
        ExpectThrow<ArgumentNullException>(() => new FlatFileItemReader<Row>(null!, new RowMapper()));
        ExpectThrow<ArgumentNullException>(() => new FlatFileItemReader<Row>(new MemoryStream([]), null!));
        ExpectThrow<ArgumentNullException>(() => new FlatFileItemReader<Row>(new MemoryStream([]), new RowMapper()).Restore(null!));
        ExpectThrow<ArgumentNullException>(() => new FlatFileItemReader<Row>(new MemoryStream([]), new RowMapper()).Save(null!));
    }

    // ---------- FlatFileItemWriter ----------

    [Test]
    public async Task FlatFileWriter_Writes_Header_Then_Chunks()
    {
        using var stream = new MemoryStream();
        await using var writer = new FlatFileItemWriter<Row>(
            stream,
            new RowExtractor(),
            new FlatFileWriterOptions { WriteHeader = true, HeaderLines = ["id,name"] });

        await writer.WriteAsync(new[] { new Row(1, "alice"), new Row(2, "bob") }, CancellationToken.None);
        await writer.WriteAsync(new[] { new Row(3, "carol") }, CancellationToken.None);
        await writer.FinishAsync(CancellationToken.None);

        string text = Encoding.UTF8.GetString(stream.ToArray());
        await Assert.That(text).IsEqualTo("id,name\n1,alice\n2,bob\n3,carol\n");
    }

    [Test]
    public async Task FlatFileWriter_Uses_The_Configured_Line_Separator()
    {
        using var stream = new MemoryStream();
        await using var writer = new FlatFileItemWriter<Row>(
            stream,
            new RowExtractor(),
            new FlatFileWriterOptions { NewLine = "\r\n", WriteHeader = true, HeaderLines = ["id,name"] });

        await writer.WriteAsync(new[] { new Row(1, "alice") }, CancellationToken.None);

        string text = Encoding.UTF8.GetString(stream.ToArray());
        await Assert.That(text).IsEqualTo("id,name\r\n1,alice\r\n");
    }

    [Test]
    public async Task FlatFileWriter_Flushes_When_A_Chunk_Exceeds_The_Buffer()
    {
        using var stream = new MemoryStream();
        await using var writer = new FlatFileItemWriter<Row>(
            stream,
            new RowExtractor(),
            new FlatFileWriterOptions { BufferSize = 1024 });

        var rows = new List<Row>();
        for (int i = 1; i <= 100; i++)
        {
            rows.Add(new Row(i, new string('y', 30)));
        }

        await writer.WriteAsync(rows.ToArray(), CancellationToken.None);
        await writer.FinishAsync(CancellationToken.None);

        string text = Encoding.UTF8.GetString(stream.ToArray());
        int records = 0;
        foreach (char c in text)
        {
            if (c == '\n')
            {
                records++;
            }
        }

        await Assert.That(records).IsEqualTo(100);
        await Assert.That(text.EndsWith("100," + new string('y', 30) + "\n")).IsTrue();
    }

    [Test]
    public async Task FlatFileWriter_Grows_The_Buffer_For_A_Wide_Record()
    {
        using var stream = new MemoryStream();
        await using var writer = new FlatFileItemWriter<Row>(
            stream,
            new RowExtractor(),
            new FlatFileWriterOptions { BufferSize = 1024 });

        // 1023 caractères : le record remplit le buffer (flush du record seul), puis la
        // marge de record force EnsureRecordRoom à doubler la location pour le suivant.
        string wide = new('z', 1021);
        await writer.WriteAsync(new[] { new Row(1, wide) }, CancellationToken.None);
        await writer.WriteAsync(new[] { new Row(2, wide) }, CancellationToken.None);
        await writer.FinishAsync(CancellationToken.None);

        string text = Encoding.UTF8.GetString(stream.ToArray());
        await Assert.That(text).IsEqualTo($"1,{wide}\n2,{wide}\n");
    }

    [Test]
    public async Task FlatFileWriter_Rejects_Missing_Arguments()
    {
        ExpectThrow<ArgumentNullException>(() => new FlatFileItemWriter<Row>(null!, new RowExtractor()));
        ExpectThrow<ArgumentNullException>(() => new FlatFileItemWriter<Row>(new MemoryStream([]), null!));
    }

    // ---------- Mappers de records ----------

    [Test]
    public async Task DelimitedMapper_Parses_Each_Column_As_A_Span()
    {
        using var mapper = new DelimitedRecordMapper<Row>(
            [
                (ReadOnlySpan<char> field) => int.Parse(field, System.Globalization.CultureInfo.InvariantCulture),
                (ReadOnlySpan<char> field) => field.ToString(),
            ],
            (ReadOnlySpan<object?> values) => new Row((int)values[0]!, (string)values[1]!));

        Row row = mapper.Map("7,alice".AsSpan(), 1);

        await Assert.That(row).IsEqualTo(new Row(7, "alice"));
        await Assert.That(mapper.Delimiter).IsEqualTo(',');
    }

    [Test]
    public async Task DelimitedMapper_Leaves_Missing_Trailing_Columns_Null()
    {
        using var mapper = new DelimitedRecordMapper<Row>(
            [
                (ReadOnlySpan<char> field) => int.Parse(field, System.Globalization.CultureInfo.InvariantCulture),
                (ReadOnlySpan<char> field) => field.ToString(),
                (ReadOnlySpan<char> field) => field.IsEmpty ? null : field.ToString(),
            ],
            (ReadOnlySpan<object?> values) => new Row((int)values[0]!, values[2] is string s ? s : "missing"));

        Row row = mapper.Map("7,alice".AsSpan(), 1);

        await Assert.That(row.Name).IsEqualTo("missing");
    }

    [Test]
    public async Task DelimitedMapper_Filters_Records_Failing_The_Validator()
    {
        using var mapper = new DelimitedRecordMapper<Row>(
            [
                (ReadOnlySpan<char> field) => int.Parse(field, System.Globalization.CultureInfo.InvariantCulture),
                (ReadOnlySpan<char> field) => field.ToString(),
            ],
            (ReadOnlySpan<object?> values) => new Row((int)values[0]!, (string)values[1]!),
            ',',
            new NegativeIdFilter());

        await Assert.That(mapper.Map("1,alice".AsSpan(), 1)).IsNotNull();
        await Assert.That(mapper.Map("-1,bob".AsSpan(), 2)).IsNull();
    }

    [Test]
    public async Task DelimitedMapper_Rejects_Empty_Column_Table()
    {
        ExpectThrow<ArgumentException>(() => new DelimitedRecordMapper<Row>([], (ReadOnlySpan<object?> _) => new Row(0, "")));
        ExpectThrow<ArgumentNullException>(() => new DelimitedRecordMapper<Row>(null!, (ReadOnlySpan<object?> _) => new Row(0, "")));
        ExpectThrow<ArgumentNullException>(() => new DelimitedRecordMapper<Row>([(ReadOnlySpan<char> f) => f.Length], null!));
    }

    [Test]
    public async Task TokenMapper_Keeps_Delimiters_Inside_Quoted_Tokens()
    {
        using var mapper = new TokenRecordMapper<Row>(
            [
                (ReadOnlySpan<char> token) => int.Parse(token, System.Globalization.CultureInfo.InvariantCulture),
                (ReadOnlySpan<char> token) => token.ToString(),
            ],
            (ReadOnlySpan<object?> values) => new Row((int)values[0]!, (string)values[1]!));

        Row row = mapper.Map("1,\"smith, john\"".AsSpan(), 1);

        await Assert.That(row.Name).IsEqualTo("smith, john");
        await Assert.That(mapper.QuoteChar).IsEqualTo('"');
    }

    [Test]
    public async Task TokenMapper_Splits_Rawly_When_Quoting_Is_Disabled()
    {
        using var mapper = new TokenRecordMapper<Row>(
            [
                (ReadOnlySpan<char> token) => int.Parse(token, System.Globalization.CultureInfo.InvariantCulture),
                (ReadOnlySpan<char> token) => token.ToString(),
            ],
            (ReadOnlySpan<object?> values) => new Row((int)values[0]!, (string)values[1]!),
            ',',
            quoteChar: (char)0);

        Row row = mapper.Map("1,\"a\"b".AsSpan(), 1);

        await Assert.That(row).IsEqualTo(new Row(1, "\"a\"b"));
        await Assert.That(mapper.QuoteChar).IsEqualTo((char)0);
    }

    [Test]
    public async Task TokenMapper_Supports_A_Custom_Delimiter()
    {
        using var mapper = new TokenRecordMapper<Row>(
            [
                (ReadOnlySpan<char> token) => int.Parse(token, System.Globalization.CultureInfo.InvariantCulture),
                (ReadOnlySpan<char> token) => token.ToString(),
            ],
            (ReadOnlySpan<object?> values) => new Row((int)values[0]!, (string)values[1]!),
            delimiter: ';');

        Row row = mapper.Map("3;carol".AsSpan(), 1);

        await Assert.That(row).IsEqualTo(new Row(3, "carol"));
        await Assert.That(mapper.Delimiter).IsEqualTo(';');
    }

    [Test]
    public async Task TokenMapper_Rejects_Empty_Column_Table()
    {
        ExpectThrow<ArgumentException>(() => new TokenRecordMapper<Row>([], (ReadOnlySpan<object?> _) => new Row(0, "")));
    }

    // ---------- PagedItemReader ----------

    [Test]
    public async Task PagedReader_Paginates_By_Key_Without_Offset()
    {
        string path = TempDb();
        SeedRows(path, 7);
        var pages = new int[1];

        var reader = new PagedItemReader<Row>(
            () => new SqliteConnection($"Data Source={path}"),
            (connection, key) => BuildPage((SqliteConnection)connection, key, pages),
            MapRow,
            [0],
            pageSize: 3);

        List<Row> rows = [];
        Row? item;
        while ((item = await reader.ReadAsync(CancellationToken.None)) is not null)
        {
            rows.Add(item);
        }

        await Assert.That(rows.Count).IsEqualTo(7);
        await Assert.That(reader.ItemsRead).IsEqualTo(7);
        await Assert.That(pages[0]).IsEqualTo(3); // 3 lignes, 3 lignes, 1 ligne
        await reader.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(path);
    }

    [Test]
    public async Task PagedReader_Saves_And_Restores_The_Keyset_Watermark()
    {
        string path = TempDb();
        SeedRows(path, 5);
        ExecutionContext context = new();
        var pages = new int[1];

        var first = new PagedItemReader<Row>(
            () => new SqliteConnection($"Data Source={path}"),
            (connection, key) => BuildPage((SqliteConnection)connection, key, pages),
            MapRow,
            [0],
            pageSize: 2);

        await first.ReadAsync(CancellationToken.None);
        await first.ReadAsync(CancellationToken.None);
        first.Save(context);
        await first.DisposeAsync();

        string watermark = context.GetAsString(PagedItemReader<Row>.KeysetCursorKey);
        await Assert.That(watermark).IsEqualTo("2");

        var resumed = new PagedItemReader<Row>(
            () => new SqliteConnection($"Data Source={path}"),
            (connection, key) => BuildPage((SqliteConnection)connection, key, pages),
            MapRow,
            [0],
            pageSize: 2);

        resumed.Restore(context);
        Row? next = await resumed.ReadAsync(CancellationToken.None);

        await Assert.That(next).IsEqualTo(new Row(3, "row-3"));
        await Assert.That((await resumed.ReadAsync(CancellationToken.None))).IsEqualTo(new Row(4, "row-4"));
        await resumed.DisposeAsync();

        SqliteConnection.ClearAllPools();
        File.Delete(path);
    }

    [Test]
    public async Task PagedReader_Keeps_One_Connection_For_The_Step()
    {
        string path = TempDb();
        SeedRows(path, 2);
        var opens = new int[1];

        var reader = new PagedItemReader<Row>(
            () =>
            {
                opens[0]++;
                return new SqliteConnection($"Data Source={path}");
            },
            (connection, key) => BuildPage((SqliteConnection)connection, key, new int[1]),
            MapRow,
            [0],
            pageSize: 1);

        await reader.ReadAsync(CancellationToken.None);
        await reader.ReadAsync(CancellationToken.None);
        await reader.ReadAsync(CancellationToken.None); // page vide : épuisé

        await Assert.That(opens[0]).IsEqualTo(1);
        await Assert.That((await reader.ReadAsync(CancellationToken.None))).IsNull();
        await reader.DisposeAsync();

        SqliteConnection.ClearAllPools();
        File.Delete(path);
    }

    [Test]
    public async Task PagedReader_Rejects_Missing_Arguments()
    {
        ExpectThrow<ArgumentNullException>(() => new PagedItemReader<Row>(null!, (c, k) => new SqliteCommand(), r => new Row(0, ""), [0]));
        ExpectThrow<ArgumentNullException>(() => new PagedItemReader<Row>(() => new SqliteConnection(), null!, r => new Row(0, ""), [0]));
        ExpectThrow<ArgumentNullException>(() => new PagedItemReader<Row>(() => new SqliteConnection(), (c, k) => new SqliteCommand(), null!, [0]));
        ExpectThrow<ArgumentNullException>(() => new PagedItemReader<Row>(() => new SqliteConnection(), (c, k) => new SqliteCommand(), r => new Row(0, ""), null!));
        ExpectThrow<ArgumentOutOfRangeException>(() => new PagedItemReader<Row>(() => new SqliteConnection(), (c, k) => new SqliteCommand(), r => new Row(0, ""), [0], 0));
    }

    // ---------- DbBatchItemWriter ----------

    [Test]
    public async Task DbWriter_Binds_Parameters_And_Commits_Per_Chunk()
    {
        string path = TempDb();
        SeedTable(path);
        var rows = new[] { new Row(1, "alice"), new Row(2, "bob") };

        var writer = NewDbWriter(path);
        await writer.WriteAsync(rows, CancellationToken.None);
        await Assert.That(writer.RowsAffected).IsEqualTo(2);
        await writer.CommitAsync(CancellationToken.None);

        // Les lignes commises sont visibles par la suite ; la transaction repart.
        await writer.WriteAsync(new[] { new Row(3, "carol") }, CancellationToken.None);
        await Assert.That(writer.RowsAffected).IsEqualTo(3);

        // Le deuxième chunk est en transaction en attente : non visible hors de la connexion.
        List<Row> committed = ReadRows(path);
        await Assert.That(committed.Count).IsEqualTo(2);

        await writer.CommitAsync(CancellationToken.None);
        List<Row> persisted = ReadRows(path);
        await Assert.That(persisted.Count).IsEqualTo(3);
        await Assert.That(persisted[^1]).IsEqualTo(new Row(3, "carol"));

        await writer.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(path);
    }

    [Test]
    public async Task DbWriter_Rolls_Back_The_Pending_Transaction_On_Dispose()
    {
        string path = TempDb();
        SeedTable(path);

        var writer = NewDbWriter(path);
        await writer.WriteAsync(new[] { new Row(1, "alice") }, CancellationToken.None);
        await writer.DisposeAsync();

        await Assert.That(ReadRows(path).Count).IsEqualTo(0);
        SqliteConnection.ClearAllPools();
        File.Delete(path);
    }

    [Test]
    public async Task DbWriter_Runs_Without_A_Transaction_When_Not_Transactional()
    {
        string path = TempDb();
        SeedTable(path);

        var writer = new DbBatchItemWriter<Row>(
            () => new SqliteConnection($"Data Source={path}"),
            "INSERT INTO rows(id, name) VALUES($id, $name)",
            connection =>
            [
                BuildParameter(connection, "$id", System.Data.DbType.Int32),
                BuildParameter(connection, "$name", System.Data.DbType.String),
            ],
            (item, parameters) =>
            {
                parameters[0].Value = item.Id;
                parameters[1].Value = item.Name;
            },
            transactional: false);

        await writer.WriteAsync(new[] { new Row(1, "alice") }, CancellationToken.None);
        await Assert.That(ReadRows(path).Count).IsEqualTo(1);
        await writer.DisposeAsync();

        SqliteConnection.ClearAllPools();
        File.Delete(path);
    }

    [Test]
    public async Task DbWriter_Rejects_Missing_Arguments()
    {
        ExpectThrow<ArgumentNullException>(() => new DbBatchItemWriter<Row>(null!, "sql", c => [], (i, p) => { }));
        ExpectThrow<ArgumentException>(() => new DbBatchItemWriter<Row>(() => new SqliteConnection(), " ", c => [], (i, p) => { }));
        ExpectThrow<ArgumentNullException>(() => new DbBatchItemWriter<Row>(() => new SqliteConnection(), "sql", null!, (i, p) => { }));
        ExpectThrow<ArgumentNullException>(() => new DbBatchItemWriter<Row>(() => new SqliteConnection(), "sql", c => [], null!));
    }

    // ---------- Helpers ----------

    static FlatFileItemReader<Row> NewReader(string content, FlatFileReaderOptions? options = null)
        => new(new MemoryStream(Encoding.UTF8.GetBytes(content)), new RowMapper(), options);

    static async Task<List<Row>> ReadAllAsync(IItemReader<Row> reader)
    {
        var items = new List<Row>();
        Row? item;
        while ((item = await reader.ReadAsync(CancellationToken.None)) is not null)
        {
            items.Add(item);
        }

        return items;
    }

    static Row MapRow(System.Data.Common.DbDataReader reader)
        => new(Convert.ToInt32(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture), reader.GetString(1));

    static DbBatchItemWriter<Row> NewDbWriter(string path)
        => new(
            () => new SqliteConnection($"Data Source={path}"),
            "INSERT INTO rows(id, name) VALUES($id, $name)",
            connection =>
            [
                BuildParameter(connection, "$id", System.Data.DbType.Int32),
                BuildParameter(connection, "$name", System.Data.DbType.String),
            ],
            (item, parameters) =>
            {
                parameters[0].Value = item.Id;
                parameters[1].Value = item.Name;
            });

    static void ExpectThrow<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        Assert.Fail($"Expected {typeof(TException).Name}.");
    }

    static string TempDb() => Path.Combine(Path.GetTempPath(), $"bifrost-items-{Guid.NewGuid():N}.db");

    static void SeedTable(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE rows(id INTEGER PRIMARY KEY, name TEXT NOT NULL)";
        command.ExecuteNonQuery();
    }

    static void SeedRows(string path, int count)
    {
        SeedTable(path);
        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        for (int i = 1; i <= count; i++)
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"INSERT INTO rows(id, name) VALUES({i}, 'row-{i}')";
            command.ExecuteNonQuery();
        }
    }

    static List<Row> ReadRows(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name FROM rows ORDER BY id";
        using var reader = command.ExecuteReader();
        var rows = new List<Row>();
        while (reader.Read())
        {
            rows.Add(MapRow(reader));
        }

        return rows;
    }

    static SqliteCommand BuildPage(SqliteConnection connection, object?[] key, int[] pages)
    {
        pages[0]++;
        var command = connection.CreateCommand();
        if (key.Length == 0)
        {
            command.CommandText = "SELECT id, name FROM rows ORDER BY id LIMIT 3";
            return command;
        }

        command.CommandText = "SELECT id, name FROM rows WHERE id > $k ORDER BY id LIMIT 3";
        var parameter = new SqliteParameter("$k", key[0]);
        command.Parameters.Add(parameter);
        return command;
    }

    static System.Data.Common.DbParameter BuildParameter(System.Data.Common.DbConnection connection, string name, System.Data.DbType type)
        => new SqliteParameter { ParameterName = name, DbType = type };

    // Mapper d'une ligne délimitée id,name.
    sealed class RowMapper : IRecordMapper<Row>
    {
        public Row Map(ReadOnlySpan<char> record, long line)
        {
            int index = record.IndexOf(',');
            if (index < 0)
            {
                return default!;
            }

            int id = int.Parse(record.Slice(0, index), System.Globalization.CultureInfo.InvariantCulture);
            string name = record.Slice(index + 1).ToString();
            return new Row(id, name);
        }
    }

    // Extracteur d'une ligne délimitée id,name.
    sealed class RowExtractor : IRecordExtractor<Row>
    {
        public void Extract(Row item, Span<char> destination, out int charsWritten)
        {
            // Le writer réserve la place du séparateur : destination = place - séparateur.
            if (!item.Id.TryFormat(destination, out int idLength, default, System.Globalization.CultureInfo.InvariantCulture))
            {
                charsWritten = 0;
                throw new InvalidOperationException("Record does not fit the buffer.");
            }

            destination[idLength] = ',';
            var name = item.Name.AsSpan();
            name.CopyTo(destination.Slice(idLength + 1));
            charsWritten = idLength + 1 + name.Length;
        }
    }

    sealed class NegativeIdFilter : IRecordValidator<Row>
    {
        public bool Validate(Row record) => record.Id > 0;
    }
}
