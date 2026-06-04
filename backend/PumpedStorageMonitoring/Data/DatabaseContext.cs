using System.Data;
using Dapper;
using Npgsql;

namespace PumpedStorageMonitoring.Data;

public class DatabaseContext
{
    private readonly string _connectionString;

    public DatabaseContext(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("TimescaleDB") 
            ?? throw new ArgumentNullException(nameof(configuration));
    }

    public IDbConnection CreateConnection() => new NpgsqlConnection(_connectionString);

    public async Task InitializeDatabase()
    {
        using var connection = CreateConnection();
        await connection.ExecuteAsync(@"
            CREATE EXTENSION IF NOT EXISTS timescaledb;
        ");
    }
}
