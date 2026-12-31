using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace ExpenseFlow.Infrastructure.Persistence;

/// <summary>Creates connections for queries that bypass EF Core.</summary>
internal interface IDbConnectionFactory
{
    /// <summary>Returns a closed connection. The caller disposes it.</summary>
    DbConnection Create();
}

internal sealed class SqlConnectionFactory(string connectionString) : IDbConnectionFactory
{
    public DbConnection Create() => new SqlConnection(connectionString);
}
