using System.Data.Common;
using BarPos.Sinew.Sdk;
using MySqlConnector;
using SinewPlugins.Common;

namespace SinewPlugins.MySql;

public sealed class Plugin : ISinewPlugin
{
    public string Name => "mysql";

    public void Register(IPluginRegistry registry) => registry.AddDatabase(new MySqlDatabase());
}

/// <summary>
/// <c>read sql "mysql://user@host:3306/shop" "select …"</c>, or <c>mariadb://…</c>, or MySqlConnector's own
/// form after the scheme: <c>mysql:Server=db;Database=shop;User ID=app;Password=${DB_PASSWORD}</c>.
/// </summary>
public sealed class MySqlDatabase : AdoDatabase
{
    private const string Example = "mysql://user:${DB_PASSWORD}@host:3306/database";

    public override string Name => "MySQL";

    public override IReadOnlyList<string> Schemes => ["mysql", "mariadb"];

    protected override DbConnection Open(string connection) => new MySqlConnection(ConnectionString(connection));

    public static string ConnectionString(string connection)
    {
        var url = ConnectionUrl.Parse(connection, Example);
        try
        {
            if (url.KeyValues is { } keyValues)
            {
                return new MySqlConnectionStringBuilder(keyValues).ConnectionString;
            }

            var builder = new MySqlConnectionStringBuilder { Server = url.Host, Database = url.Database };
            if (url.Port is int port)
            {
                builder.Port = (uint)port;
            }

            if (url.User is not null)
            {
                builder.UserID = url.User;
            }

            if (url.Password is not null)
            {
                builder.Password = url.Password;
            }

            foreach (var (key, value) in url.Options)
            {
                builder[key switch { "sslmode" or "ssl-mode" => "SslMode", _ => key }] = value;
            }

            return builder.ConnectionString;
        }
        catch (ArgumentException ex)
        {
            throw new SinewPluginException($"this MySQL connection is not valid: {ex.Message}");
        }
    }

    protected override object? Convert(object value) => value switch
    {
        MySqlDateTime { IsValidDateTime: true } dt => dt.GetDateTime(),
        MySqlDateTime => null, // 0000-00-00
        MySqlDecimal d => d.Value,
        _ => value.ToString(),
    };
}
