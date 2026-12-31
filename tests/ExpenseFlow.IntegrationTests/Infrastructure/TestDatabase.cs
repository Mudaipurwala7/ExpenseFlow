using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace ExpenseFlow.IntegrationTests.Infrastructure;

/// <summary>
/// A database that exists only for this test run. Its name is always generated, so tests cannot
/// reach another database, whatever the configured connection string points at.
/// </summary>
public sealed class TestDatabase
{
    public const string ConnectionStringVariable = "EXPENSEFLOW_TEST_CONNECTION_STRING";
    private const string NamePrefix = "ExpenseFlow_IntegrationTests_";

    private readonly string _masterConnectionString;

    public TestDatabase()
    {
        // Only the server and the login are taken from the configuration.
        var builder = new SqlConnectionStringBuilder(FindServer());

        builder.InitialCatalog = "master";
        _masterConnectionString = builder.ConnectionString;

        Name = NamePrefix + Guid.NewGuid().ToString("N")[..12];
        builder.InitialCatalog = Name;
        ConnectionString = builder.ConnectionString;
    }

    public string Name { get; }
    public string ConnectionString { get; }

    public async Task DropAsync()
    {
        // Pooled connections would keep the database in use.
        SqlConnection.ClearAllPools();

        await using var connection = new SqlConnection(_masterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            IF DB_ID(N'{Name}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{Name}];
            END
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static string FindServer()
    {
        var configured = Environment.GetEnvironmentVariable(ConnectionStringVariable);
        if (!string.IsNullOrWhiteSpace(configured)) return configured;

        if (ReadPasswordFromDotEnv() is { } password)
        {
            return new SqlConnectionStringBuilder
            {
                DataSource = "localhost,14333",
                UserID = "sa",
                Password = password,
                TrustServerCertificate = true,
            }.ConnectionString;
        }

        var userSecrets = new ConfigurationBuilder().AddUserSecrets<Program>(optional: true).Build();
        if (userSecrets.GetConnectionString("ExpenseFlow") is { Length: > 0 } secret) return secret;

        throw new InvalidOperationException(
            $"No SQL Server is configured for the integration tests. Copy .env.example to .env and run " +
            $"'docker compose up -d', or set {ConnectionStringVariable} (see README).");
    }

    private static string? ReadPasswordFromDotEnv()
    {
        const string key = "MSSQL_SA_PASSWORD=";

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ExpenseFlow.slnx")))
        {
            directory = directory.Parent;
        }

        var path = directory is null ? null : Path.Combine(directory.FullName, ".env");
        if (path is null || !File.Exists(path)) return null;

        return File.ReadLines(path)
            .Where(line => line.StartsWith(key, StringComparison.Ordinal))
            .Select(line => line[key.Length..].Trim())
            .FirstOrDefault(value => value.Length > 0);
    }
}
