using System.Data.Common;
using BarPos.Sinew.Sdk;
using Microsoft.Data.SqlClient;
using SinewPlugins.Common;

namespace SinewPlugins.SqlServer;

public sealed class Plugin : ISinewPlugin
{
    public string Name => "sqlserver";

    public void Register(IPluginRegistry registry) => registry.AddDatabase(new SqlServerDatabase());
}

/// <summary>
/// <c>read sql "sqlserver://user@host:1433/sales" "select …"</c>, or <c>mssql://…</c>, or SqlClient's own form
/// after the scheme: <c>sqlserver:Server=db;Database=sales;Integrated Security=true</c>.
/// A URL without a user signs in with the current Windows or Kerberos account (Integrated Security).
/// </summary>
public sealed class SqlServerDatabase : AdoDatabase
{
    private const string Example = "sqlserver://user:${DB_PASSWORD}@host:1433/database";

    public override string Name => "SQL Server";

    public override IReadOnlyList<string> Schemes => ["sqlserver", "mssql"];

    protected override DbConnection Open(string connection) => new SqlConnection(ConnectionString(connection));

    public static string ConnectionString(string connection)
    {
        var url = ConnectionUrl.Parse(connection, Example);
        try
        {
            if (url.KeyValues is { } keyValues)
            {
                return new SqlConnectionStringBuilder(keyValues).ConnectionString;
            }

            string instance = url.Options.FirstOrDefault(o => o.Key.Equals("instance", StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } name
                ? $"\\{name}"
                : "";
            var builder = new SqlConnectionStringBuilder
            {
                DataSource = url.Host + instance + (url.Port is int port ? $",{port}" : ""),
                ApplicationName = "sinew",
            };
            if (url.Database.Length > 0)
            {
                builder.InitialCatalog = url.Database;
            }

            if (url.User is null)
            {
                builder.IntegratedSecurity = true;
            }
            else
            {
                builder.UserID = url.User;
                builder.Password = url.Password ?? "";
            }

            foreach (var (key, value) in url.Options)
            {
                if (key.Equals("instance", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                builder[key switch
                {
                    "encrypt" => "Encrypt",
                    "trustServerCertificate" or "trust_server_certificate" => "TrustServerCertificate",
                    "authentication" => "Authentication",
                    _ => key,
                }] = value;
            }

            return builder.ConnectionString;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException)
        {
            throw new SinewPluginException($"this SQL Server connection is not valid: {ex.Message}");
        }
    }

    protected override object? Convert(object value) => value switch
    {
        System.Data.SqlTypes.SqlDecimal d => d.Value,
        _ => value.ToString(),
    };
}
