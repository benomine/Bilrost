using System.Data;
using System.Data.Common;

namespace Bifrost.Data;

/// <summary>
/// Creates and drops the batch schema. Statements come from <see cref="ISqlDialect.CreateSchemaSql"/>
/// and are executed one command at a time on a single connection, so the DDL is idempotent and
/// allocation-free per table.
/// </summary>
public sealed class BatchSchemaInitializer
{
    private readonly ISqlDialect _dialect;
    private readonly IConnectionFactory _factory;

    public BatchSchemaInitializer(ISqlDialect dialect, IConnectionFactory factory)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(factory);
        _dialect = dialect;
        _factory = factory;
    }

    /// <summary>Creates schema, tables, and sequences if they do not exist yet.</summary>
    public ValueTask EnsureSchemaAsync(CancellationToken cancellationToken)
        => ExecuteAsync(_dialect.CreateSchemaSql, cancellationToken);

    /// <summary>Drops sequences, tables, and schema.</summary>
    public ValueTask DropSchemaAsync(CancellationToken cancellationToken)
        => ExecuteAsync(_dialect.DropSchemaSql, cancellationToken);

    private async ValueTask ExecuteAsync(IReadOnlyList<string> statements, CancellationToken cancellationToken)
    {
        var connection = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var command = connection.CreateCommand();
            try
            {
                for (var i = 0; i < statements.Count; i++)
                {
                    command.CommandText = statements[i];
                    await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                command.Dispose();
            }
        }
        finally
        {
            connection.Dispose();
        }
    }
}