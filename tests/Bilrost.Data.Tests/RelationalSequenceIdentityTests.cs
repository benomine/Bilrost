using System.Collections.Concurrent;
using System.Diagnostics;

using Bilrost.Data;
using Bilrost.Data.Sqlite;

using Microsoft.Data.Sqlite;

namespace Bilrost.Data.Tests;

[NotInParallel]
public sealed class RelationalSequenceIdentityTests
{
    [Test]
    public async Task Sequence_Identity_Persists_Job_And_Step_Executions()
    {
        string database = Path.Combine(Path.GetTempPath(), $"bilrost-sequence-{Guid.NewGuid():N}.db");
        try
        {
            var dialect = new SequenceSqliteDialect("bilrost");
            var factory = new ConnectionStringConnectionFactory(
                connectionString => new SqliteConnection(connectionString),
                $"Data Source={database}");
            var operations = new ConcurrentBag<string?>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == "Bilrost.Data",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = activity => operations.Add(activity.GetTagItem("bilrost.operation")?.ToString()),
            };
            ActivitySource.AddActivityListener(listener);

            var initializer = new BilrostSchemaInitializer(dialect, factory);
            await initializer.EnsureSchemaAsync(CancellationToken.None);

            var repository = new RelationalJobRepository(
                factory,
                dialect,
                JsonExecutionContextSerializer.Default);
            JobParameters parameters = new JobParametersBuilder().AddLong("run.id", 42L).ToJobParameters();

            JobExecution execution = repository.CreateJobExecution("sequence-job", parameters, isRestart: false);
            execution.ExecutionContext.Put("checkpoint", "saved");
            repository.Update(execution);

            var configuration = new StepConfiguration(
                "sequence-step",
                "sequence-job",
                parameters,
                (int)execution.Id,
                "sequence-job");
            StepExecution step = repository.CreateStepExecution(execution, configuration, isRestart: false);
            step.ReadCount = 3;
            step.WriteCount = 2;
            repository.Update(step);

            IJobExplorer explorer = repository;
            JobExecution storedExecution = explorer.GetJobExecution(execution.Id)!;
            StepExecution storedStep = explorer.GetStepExecutions(execution.Id).Single();

            await Assert.That(execution.JobInstance.Id).IsEqualTo(1L);
            await Assert.That(execution.Id).IsEqualTo(2L);
            await Assert.That(step.Id).IsEqualTo(1L);
            await Assert.That(storedExecution.JobInstance.Id).IsEqualTo(1L);
            await Assert.That(storedExecution.ExecutionContext.GetAsString("checkpoint")).IsEqualTo("saved");
            await Assert.That(storedStep.Id).IsEqualTo(1L);
            await Assert.That(storedStep.ReadCount).IsEqualTo(3);
            await Assert.That(storedStep.WriteCount).IsEqualTo(2);
            await Assert.That(operations.All(operation => operation is "insert" or "read" or "update" or "next")).IsTrue();
            await Assert.That(operations.Count(operation => operation == "next")).IsEqualTo(3);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(database);
        }
    }

    sealed class SequenceSqliteDialect(string schemaName) : RelationalSqlDialect
    {
        private const string SequenceTable = "BATCH_SEQUENCE";

        public override string SchemaName => schemaName;

        public override string QuoteIdentifier(string identifier) => $"\"{identifier}\"";

        protected override string TextType => "TEXT";

        protected override string VarcharType(int length) => "TEXT";

        protected override string BigIntType => "INTEGER";

        protected override string CharType => "CHAR(1)";

        protected override string TimestampType => "TEXT";

        public override IdentityStrategy IdentityStrategy => IdentityStrategy.Sequence;

        public override string NextIdSql(string sequenceName)
            => $"UPDATE {Qualify(SequenceTable)} SET \"value\" = \"value\" + 1 WHERE \"name\" = '{sequenceName}' RETURNING \"value\"";

        public override string Qualify(string table) => $"\"{schemaName}_{table}\"";

        protected override IEnumerable<string> CreateSequenceSql =>
        [
            $"CREATE TABLE IF NOT EXISTS {Qualify(SequenceTable)} (\"name\" TEXT PRIMARY KEY, \"value\" INTEGER NOT NULL)",
            $"INSERT OR IGNORE INTO {Qualify(SequenceTable)} (\"name\", \"value\") VALUES ('{BilrostTables.JobSequence}', 0), ('{BilrostTables.StepSequence}', 0)",
        ];

        protected override IEnumerable<string> DropSequenceSql =>
        [
            $"DROP TABLE IF EXISTS {Qualify(SequenceTable)}",
        ];
    }
}