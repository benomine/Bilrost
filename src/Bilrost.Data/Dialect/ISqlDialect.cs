namespace Bilrost.Data;

/// <summary>
/// Dialect contract for the relational job repository: identifier quoting, schema qualification,
/// idempotent DDL, id generation, the cached SQL text of every repository statement, and the
/// context-size limits of the target engine.
/// </summary>
public interface ISqlDialect
{
    /// <summary>Schema that owns the batch tables.</summary>
    string SchemaName { get; }

    /// <summary>Schema-qualified, quoted table name.</summary>
    string Qualify(string table);

    /// <summary>Quotes an identifier for this engine.</summary>
    string QuoteIdentifier(string identifier);

    /// <summary>Table name qualified by a schema declared on the record; falls back to <see cref="SchemaName"/> when the record declares none.</summary>
    string Qualify(string? schema, string table);

    /// <summary>Column type for one mapped field, sized by the declared width when it is known.</summary>
    string ColumnType(System.Data.DbType dbType, int? width);

    /// <summary>Idempotent CREATE TABLE for a mapped record: one column per field, typed by its database type, with a primary key over its <c>[KeyField]</c> columns.</summary>
    string CreateTableSql(string? schema, string table, System.Collections.Generic.IReadOnlyList<TableColumn> columns);

    /// <summary>Idempotent DROP TABLE for the table of a mapped record.</summary>
    string DropTableSql(string? schema, string table);

    /// <summary>Idempotent DDL: schema, tables, sequences. Executed in order, one statement per command.</summary>
    IReadOnlyList<string> CreateSchemaSql { get; }

    /// <summary>Idempotent teardown: sequences, tables, schema. Executed in order.</summary>
    IReadOnlyList<string> DropSchemaSql { get; }

    /// <summary>Selects the next value of the job id generator (sequence, identity, or counter table).</summary>
    string NextIdSql { get; }

    string InsertJobInstanceSql { get; }
    string SelectJobInstanceSql { get; }
    string SelectJobExecutionSql { get; }
    string InsertJobExecutionSql { get; }
    string UpdateJobExecutionSql { get; }
    string InsertJobExecutionParamsSql { get; }
    string SelectJobExecutionParamsSql { get; }
    string InsertJobContextSql { get; }
    string UpdateJobContextSql { get; }
    string SelectJobContextSql { get; }
    string InsertStepExecutionSql { get; }
    string UpdateStepExecutionSql { get; }
    string SelectStepExecutionsSql { get; }
    string InsertStepContextSql { get; }
    string UpdateStepContextSql { get; }
    string SelectStepContextSql { get; }

    /// <summary>Upper bound in bytes accepted for a persisted <c>SHORT_CONTEXT</c>.</summary>
    int MaxContextBytes { get; }

    /// <summary>True when the engine can store the context as a native JSON column.</summary>
    bool SupportsJsonColumn { get; }
}

/// <summary>How the engine produces row ids for the batch tables.</summary>
public enum IdentityStrategy
{
    /// <summary>A named sequence supplies ids before the insert (SqlServer, Postgres).</summary>
    Sequence = 0,

    /// <summary>An autoincrement primary key supplies the id at insert time (Sqlite).</summary>
    AutoIncrement = 1,
}