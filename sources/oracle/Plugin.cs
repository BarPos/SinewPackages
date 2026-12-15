using System.Data.Common;
using BarPos.Sinew.Sdk;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;
using SinewPlugins.Common;

namespace SinewPlugins.Oracle;

public sealed class Plugin : ISinewPlugin
{
    public string Name => "oracle";

    public void Register(IPluginRegistry registry) => registry.AddDatabase(new OracleDatabase());
}

/// <summary>
/// <c>read sql "oracle://user@host:1521/service" "select …"</c>, or ODP.NET's own form after the scheme:
/// <c>oracle:User Id=app;Password=${DB_PASSWORD};Data Source=host:1521/service</c>. Parameters are written
/// <c>:name</c> in Oracle SQL.
/// </summary>
public sealed class OracleDatabase : AdoDatabase
{
    private const string Example = "oracle://user:${DB_PASSWORD}@host:1521/service_name";

    public override string Name => "Oracle";

    public override IReadOnlyList<string> Schemes => ["oracle"];

    protected override string ParameterPrefix => "";

    // Oracle returns unquoted names in capitals (TOTAL); Sinew code reads them in lower case. Quoted
    // names with lower-case letters ("Total") keep their case.
    protected override string ColumnName(string name)
        => name.Any(char.IsLower) ? name : name.ToLowerInvariant();

    // an Oracle DATE has a time of day too
    protected override bool DateTypeIsDateOnly => false;

    protected override DbConnection Open(string connection) => new OracleConnection(ConnectionString(connection));

    protected override void Prepare(DbCommand command) => ((OracleCommand)command).BindByName = true;

    public static string ConnectionString(string connection)
    {
        var url = ConnectionUrl.Parse(connection, Example);
        try
        {
            if (url.KeyValues is { } keyValues)
            {
                return new OracleConnectionStringBuilder(keyValues).ConnectionString;
            }

            var builder = new OracleConnectionStringBuilder
            {
                DataSource = $"{url.Host}:{url.Port ?? 1521}/{url.Database}",
            };
            if (url.User is not null)
            {
                builder.UserID = url.User;
                builder.Password = url.Password ?? "";
            }

            foreach (var (key, value) in url.Options)
            {
                builder[key] = value;
            }

            return builder.ConnectionString;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException)
        {
            throw new SinewPluginException($"this Oracle connection is not valid: {ex.Message}");
        }
    }

    // ODP.NET reads NUMBER(p,s) with a small precision as a .NET double or single (type name "Double" or "Single");
    // NUMBER is exact, so keep it a number. BINARY_FLOAT and BINARY_DOUBLE (type names "BinaryFloat", "BinaryDouble")
    // stay floats.
    protected override string ColumnKind(string kind, string typeName) =>
        typeName.ToLowerInvariant() is "decimal" or "double" or "single" or "byte" or "int16" or "int32" or "int64"
            ? "number"
            : kind;

    protected override object? Convert(object value) => value switch
    {
        OracleDecimal { IsNull: false } d => OracleDecimal.SetPrecision(d, 28).Value,
        OracleDate { IsNull: false } d => d.Value,
        OracleTimeStamp { IsNull: false } t => t.Value,
        OracleTimeStampTZ { IsNull: false } t => t.Value,
        OracleTimeStampLTZ { IsNull: false } t => t.Value,
        INullable { IsNull: true } => null,
        _ => value.ToString(),
    };
}
