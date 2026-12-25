using System.Data;
using System.Globalization;
using Dapper;

namespace IzzyBlazor.Dapper;

/// <summary>
/// Dapper type handlers for what SQLite keeps as text or as a double: a <see cref="Guid"/>, a
/// <see cref="DateTimeOffset"/>, and a <see cref="decimal"/> (EF Core writes all three as text; a
/// NUMERIC column reads 1234.56 back as 1234.5599999…). A <see cref="double"/> and a <see cref="float"/>
/// too: a NUMERIC column keeps 3 as an integer and 12.5 as a real, row by row, and Dapper reads every row
/// as the first one's type. They read what SQL Server and PostgreSQL return as it is, so registering them
/// is safe whatever the database.
/// </summary>
public static class SqlTypes
{
    private static int _registered;

    /// <summary>Registers the handlers with Dapper, once. <c>AddSqlDataSource</c> calls it.</summary>
    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 1)
        {
            return;
        }

        // Dapper's own mapping for these types comes before a handler; take it out first.
        foreach (var type in new[] { typeof(Guid), typeof(Guid?), typeof(DateTimeOffset), typeof(DateTimeOffset?), typeof(decimal), typeof(decimal?), typeof(double), typeof(double?), typeof(float), typeof(float?) })
        {
            SqlMapper.RemoveTypeMap(type);
        }

        SqlMapper.AddTypeHandler(new GuidHandler());
        SqlMapper.AddTypeHandler(new DateTimeOffsetHandler());
        SqlMapper.AddTypeHandler(new DecimalHandler());
        SqlMapper.AddTypeHandler(new DoubleHandler());
        SqlMapper.AddTypeHandler(new SingleHandler());
    }

    private sealed class GuidHandler : SqlMapper.TypeHandler<Guid>
    {
        public override Guid Parse(object value) => value switch
        {
            Guid g => g,
            string s => Guid.Parse(s),
            byte[] { Length: 16 } bytes => new Guid(bytes),
            _ => throw new DataException($"A {value.GetType().Name} isn't a Guid."),
        };

        public override void SetValue(IDbDataParameter parameter, Guid value) => parameter.Value = value;
    }

    private sealed class DateTimeOffsetHandler : SqlMapper.TypeHandler<DateTimeOffset>
    {
        public override DateTimeOffset Parse(object value) => value switch
        {
            DateTimeOffset d => d,
            DateTime d => new DateTimeOffset(d),
            string s => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture),
            _ => throw new DataException($"A {value.GetType().Name} isn't a DateTimeOffset."),
        };

        // PostgreSQL keeps the moment alone, and its client refuses an offset that isn't UTC's.
        public override void SetValue(IDbDataParameter parameter, DateTimeOffset value) =>
            parameter.Value = parameter.GetType().Name == "NpgsqlParameter" ? value.ToUniversalTime() : value;
    }

    private sealed class DecimalHandler : SqlMapper.TypeHandler<decimal>
    {
        public override decimal Parse(object value) => value switch
        {
            decimal d => d,
            // A double's shortest form: 1234.56, not 1234.5599999999999454.
            double d => decimal.Parse(d.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture),
            float f => decimal.Parse(f.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture),
            string s => decimal.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture),
            _ => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
        };

        public override void SetValue(IDbDataParameter parameter, decimal value)
        {
            parameter.DbType = DbType.Decimal;
            parameter.Value = value;
        }
    }

    private sealed class DoubleHandler : SqlMapper.TypeHandler<double>
    {
        public override double Parse(object value) => Convert.ToDouble(value, CultureInfo.InvariantCulture);

        public override void SetValue(IDbDataParameter parameter, double value)
        {
            parameter.DbType = DbType.Double;
            parameter.Value = value;
        }
    }

    private sealed class SingleHandler : SqlMapper.TypeHandler<float>
    {
        public override float Parse(object value) => Convert.ToSingle(value, CultureInfo.InvariantCulture);

        public override void SetValue(IDbDataParameter parameter, float value)
        {
            parameter.DbType = DbType.Single;
            parameter.Value = value;
        }
    }
}
