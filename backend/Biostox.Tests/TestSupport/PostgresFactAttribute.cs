using Npgsql;
using Xunit;

namespace Biostox.Tests.TestSupport;

/// <summary>
/// A test that needs a real PostgreSQL server. Skipped unless <c>BIOSTOX_TEST_POSTGRES</c> holds a connection
/// string for a user that may create databases, for example
/// <c>Host=localhost;Port=5432;Username=postgres;Password=postgres</c>.
/// </summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public const string EnvironmentVariable = "BIOSTOX_TEST_POSTGRES";

    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(ServerConnectionString))
            Skip = $"Set {EnvironmentVariable} to a PostgreSQL connection string to run this test.";
    }

    public static string? ServerConnectionString => Environment.GetEnvironmentVariable(EnvironmentVariable);
}

/// <summary>The theory form of <see cref="PostgresFactAttribute"/>.</summary>
public sealed class PostgresTheoryAttribute : TheoryAttribute
{
    public PostgresTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(PostgresFactAttribute.ServerConnectionString))
            Skip = $"Set {PostgresFactAttribute.EnvironmentVariable} to a PostgreSQL connection string to run this test.";
    }
}

/// <summary>
/// A uniquely named database on the <see cref="PostgresFactAttribute"/> server. It is not created up front
/// (the migrator creates it) and is dropped on dispose.
/// </summary>
public sealed class TemporaryDatabase : IAsyncDisposable
{
    private readonly string _serverConnectionString;

    private TemporaryDatabase(string serverConnectionString)
    {
        _serverConnectionString = serverConnectionString;
        Name = $"biostox_test_{Guid.NewGuid():N}"[..29];
        ConnectionString = new NpgsqlConnectionStringBuilder(serverConnectionString) { Database = Name }.ConnectionString;
    }

    public string Name { get; }

    public string ConnectionString { get; }

    public static TemporaryDatabase Create() =>
        new(PostgresFactAttribute.ServerConnectionString
            ?? throw new InvalidOperationException($"{PostgresFactAttribute.EnvironmentVariable} is not set."));

    /// <summary>Creates the (empty) database, for tests that restore a dump into it.</summary>
    public async Task CreateAsync()
    {
        var admin = new NpgsqlConnectionStringBuilder(_serverConnectionString) { Database = "postgres" };
        await using var connection = new NpgsqlConnection(admin.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{Name}\"", connection);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<string?> TextAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    public async Task<long> ScalarAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        var admin = new NpgsqlConnectionStringBuilder(_serverConnectionString) { Database = "postgres" };
        await using var connection = new NpgsqlConnection(admin.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{Name}\" WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync();
    }
}
