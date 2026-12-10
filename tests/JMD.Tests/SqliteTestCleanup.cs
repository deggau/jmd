using Microsoft.Data.Sqlite;

namespace JMD.Tests;

internal static class SqliteTestCleanup
{
    public static void ClearPools(params string[] databasePaths)
    {
        foreach (var databasePath in databasePaths)
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = databasePath
            }.ToString());
            SqliteConnection.ClearPool(connection);
        }
    }
}
