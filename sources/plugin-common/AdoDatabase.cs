using System.Data;
using System.Data.Common;
using System.Globalization;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Common;

/// <summary>
/// A database reached through ADO.NET. Subclasses open the connection; this class runs the query, binds the
/// parameters from <c>with { … }</c> and turns the rows into a <see cref="SinewTable"/>.
/// </summary>
public abstract class AdoDatabase : IDatabase
{
    /// <inheritdoc/>
    public abstract string Name { get; }

    /// <inheritdoc/>
    public abstract IReadOnlyList<string> Schemes { get; }

    /// <summary>The character that starts a named parameter in this database's SQL, such as '@'.</summary>
    protected virtual string ParameterPrefix => "@";

    /// <summary>Opens a connection for the text after the scheme (the whole connection is passed for messages).</summary>
    protected abstract DbConnection Open(string connection);

    /// <summary>Lets a database adjust a command before it runs, such as binding parameters by name.</summary>
    protected virtual void Prepare(DbCommand command)
    {
    }

    /// <summary>False for databases whose DATE type also holds a time of day, such as Oracle: those become date-times.</summary>
    protected virtual bool DateTypeIsDateOnly => true;

    /// <summary>The column name Sinew code uses for a name the database returned.</summary>
    protected virtual string ColumnName(string name) => name;

    /// <summary>Turns a driver value that the general rules do not cover into a Sinew value.</summary>
    protected virtual object? Convert(object value) => value.ToString();

    /// <inheritdoc/>
    public SinewTable Query(string connection, string query, IReadOnlyDictionary<string, object?> parameters)
    {
        DbConnection db;
        try
        {
            db = Open(connection);
            if (db.State != ConnectionState.Open)
            {
                db.Open();
            }
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException or ArgumentException or TimeoutException or System.Net.Sockets.SocketException)
        {
            throw new SinewPluginException($"cannot connect: {ex.Message}");
        }

        using (db)
        {
            using var command = db.CreateCommand();
            command.CommandText = query;
            foreach (var (name, value) in parameters)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = ParameterPrefix + name;
                parameter.Value = Parameter(value, name);
                command.Parameters.Add(parameter);
            }

            Prepare(command);
            try
            {
                using var reader = command.ExecuteReader();
                return Read(reader);
            }
            catch (DbException ex)
            {
                throw new SinewPluginException($"the database refused the query: {ex.Message}");
            }
        }
    }

    private static object Parameter(object? value, string name) => value switch
    {
        null => DBNull.Value,
        decimal or double or string or bool or DateTime => value,
        DateOnly date => date.ToDateTime(TimeOnly.MinValue),
        SinewSecret secret => secret.Reveal(),
        _ => throw new SinewPluginException($"parameter {name} cannot be a list, record or table; pass a number, text, bool or date"),
    };

    /// <summary>Reads every row of <paramref name="reader"/> into a table.</summary>
    public SinewTable Read(DbDataReader reader)
    {
        int count = reader.FieldCount;
        var names = new List<string>(count);
        var kinds = new string[count];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            string name = ColumnName(reader.GetName(i));
            if (string.IsNullOrWhiteSpace(name))
            {
                name = $"column{i + 1}";
            }

            string unique = name;
            for (int n = 2; !seen.Add(unique); n++)
            {
                unique = $"{name}_{n}";
            }

            names.Add(unique);
            kinds[i] = ColumnKind(Kind(reader, i, DateTypeIsDateOnly), SafeTypeName(reader, i));
        }

        var rows = new List<IReadOnlyList<object?>>();
        while (reader.Read())
        {
            var row = new object?[count];
            for (int i = 0; i < count; i++)
            {
                row[i] = reader.IsDBNull(i) ? null : Cell(reader.GetValue(i), kinds[i]);
            }

            rows.Add(row);
        }

        // a column whose kind the schema did not tell takes the kind of its values
        for (int i = 0; i < count; i++)
        {
            if (kinds[i] == "")
            {
                kinds[i] = Cells.KindOf(rows.Select(r => r[i]));
            }
        }

        return new SinewTable([.. names.Select((n, i) => new SinewColumn(n, kinds[i]))], rows);
    }

    /// <summary>Lets a database correct the kind guessed from the driver's .NET type, using the database's type name.</summary>
    protected virtual string ColumnKind(string kind, string typeName) => kind;

    private static string SafeTypeName(DbDataReader reader, int i)
    {
        try
        {
            return reader.GetDataTypeName(i) ?? "";
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IndexOutOfRangeException)
        {
            return "";
        }
    }

    private static string Kind(DbDataReader reader, int i, bool dateIsDateOnly)
    {
        Type? type;
        string typeName;
        try
        {
            type = reader.GetFieldType(i);
            typeName = (reader.GetDataTypeName(i) ?? "").ToLowerInvariant();
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IndexOutOfRangeException)
        {
            return "";
        }

        if (type == typeof(DateTime) && typeName is "date" && dateIsDateOnly)
        {
            return "date";
        }

        return Type.GetTypeCode(type) switch
        {
            TypeCode.Boolean => "bool",
            TypeCode.SByte or TypeCode.Byte or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32 or TypeCode.UInt32 or
                TypeCode.Int64 or TypeCode.UInt64 or TypeCode.Decimal => "number",
            TypeCode.Single or TypeCode.Double => "float",
            TypeCode.DateTime => "datetime",
            TypeCode.String or TypeCode.Char => "text",
            _ when type == typeof(DateOnly) => "date",
            _ when type == typeof(DateTimeOffset) => "datetime",
            _ when type == typeof(System.Numerics.BigInteger) => "number",
            _ => "",
        };
    }

    private object? Cell(object value, string kind)
    {
        object? cell = value switch
        {
            decimal d => d,
            double f => f,
            float f => (double)f,
            sbyte or byte or short or ushort or int or uint or long or ulong => System.Convert.ToDecimal(value, CultureInfo.InvariantCulture),
            System.Numerics.BigInteger b => (decimal)b,
            bool b => b,
            string s => s,
            char c => c.ToString(),
            DateTime dt => dt,
            DateOnly d => d,
            DateTimeOffset dto => dto.UtcDateTime,
            TimeSpan t => t.ToString("c", CultureInfo.InvariantCulture),
            TimeOnly t => t.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
            Guid g => g.ToString(),
            byte[] bytes => System.Convert.ToHexString(bytes).ToLowerInvariant(),
            _ => Convert(value),
        };
        return (kind, cell) switch
        {
            ("date", DateTime dt) => DateOnly.FromDateTime(dt),
            ("number", double f) when double.IsFinite(f) => (decimal)f,
            ("float", decimal d) => (double)d,
            ("text", not string and not null) => System.Convert.ToString(cell, CultureInfo.InvariantCulture),
            _ => cell,
        };
    }
}
