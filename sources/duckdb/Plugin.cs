using System.Data.Common;
using BarPos.Sinew.Sdk;
using DuckDB.NET.Data;
using SinewPlugins.Common;

namespace SinewPlugins.DuckDb;

public sealed class Plugin : ISinewPlugin
{
    public string Name => "duckdb";

    public void Register(IPluginRegistry registry) => registry.AddDatabase(new DuckDbDatabase());
}

/// <summary>
/// <c>read sql "duckdb:data/lake.duckdb" "select …"</c>. Files open read-only; <c>duckdb::memory:</c> is an
/// empty in-memory database, which is enough to query Parquet, CSV and JSON files with DuckDB's own SQL.
/// </summary>
public sealed class DuckDbDatabase : AdoDatabase
{
    public override string Name => "DuckDB";

    public override IReadOnlyList<string> Schemes => ["duckdb"];

    // DuckDB names parameters $name
    protected override string ParameterPrefix => "";

    protected override DbConnection Open(string connection)
    {
        string target = connection.Trim()["duckdb:".Length..];
        if (target.StartsWith("//", StringComparison.Ordinal))
        {
            target = target[2..];
        }

        if (target.Length == 0 || target == ":memory:")
        {
            return new DuckDBConnection("Data Source=:memory:");
        }

        if (target.Contains('=', StringComparison.Ordinal))
        {
            return new DuckDBConnection(target); // DuckDB's own key=value form
        }

        string full = Path.GetFullPath(target);
        if (!File.Exists(full))
        {
            throw new SinewPluginException($"database file not found: {target}; relative paths start from the folder sinew runs in");
        }

        return new DuckDBConnection($"Data Source={full};ACCESS_MODE=READ_ONLY");
    }

    protected override object? Convert(object value) => value switch
    {
        System.Numerics.BigInteger big => (decimal)big,
        _ => value.ToString(),
    };
}
