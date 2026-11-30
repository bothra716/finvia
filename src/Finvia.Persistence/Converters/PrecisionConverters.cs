using Finvia.Kernel.Primitives;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Finvia.Persistence.Converters;

/// <summary>Maps <see cref="Money4"/> to a scaled <see cref="long"/> for SQLite.</summary>
public sealed class Money4ToMinorUnitsConverter : ValueConverter<Money4, long>
{
    /// <summary>Initialises the converter.</summary>
    public Money4ToMinorUnitsConverter()
        : base(value => value.MinorUnits, stored => Money4.FromMinorUnits(stored))
    {
    }
}

/// <summary>Maps <see cref="Money4"/> to <c>numeric(19,4)</c> for PostgreSQL.</summary>
public sealed class Money4ToDecimalConverter : ValueConverter<Money4, decimal>
{
    /// <summary>Initialises the converter.</summary>
    public Money4ToDecimalConverter()
        : base(value => value.Amount, stored => Money4.FromDecimal(stored))
    {
    }
}

/// <summary>Maps <see cref="Qty4"/> to a scaled <see cref="long"/> for SQLite.</summary>
public sealed class Qty4ToMinorUnitsConverter : ValueConverter<Qty4, long>
{
    /// <summary>Initialises the converter.</summary>
    public Qty4ToMinorUnitsConverter()
        : base(value => value.MinorUnits, stored => Qty4.FromMinorUnits(stored))
    {
    }
}

/// <summary>Maps <see cref="Qty4"/> to <c>numeric(19,4)</c> for PostgreSQL.</summary>
public sealed class Qty4ToDecimalConverter : ValueConverter<Qty4, decimal>
{
    /// <summary>Initialises the converter.</summary>
    public Qty4ToDecimalConverter()
        : base(value => value.Quantity, stored => Qty4.FromDecimal(stored))
    {
    }
}

/// <summary>Maps <see cref="Rate6"/> to a scaled <see cref="long"/> for SQLite.</summary>
public sealed class Rate6ToMicroUnitsConverter : ValueConverter<Rate6, long>
{
    /// <summary>Initialises the converter.</summary>
    public Rate6ToMicroUnitsConverter()
        : base(value => value.MicroUnits, stored => Rate6.FromMicroUnits(stored))
    {
    }
}

/// <summary>Maps <see cref="Rate6"/> to <c>numeric(9,6)</c> for PostgreSQL.</summary>
public sealed class Rate6ToDecimalConverter : ValueConverter<Rate6, decimal>
{
    /// <summary>Initialises the converter.</summary>
    public Rate6ToDecimalConverter()
        : base(value => value.Value, stored => Rate6.FromDecimal(stored))
    {
    }
}

/// <summary>Maps <see cref="FxRate8"/> to a scaled <see cref="long"/> for SQLite.</summary>
public sealed class FxRate8ToNanoUnitsConverter : ValueConverter<FxRate8, long>
{
    /// <summary>Initialises the converter.</summary>
    public FxRate8ToNanoUnitsConverter()
        : base(value => value.NanoUnits, stored => FxRate8.FromNanoUnits(stored))
    {
    }
}

/// <summary>Maps <see cref="FxRate8"/> to <c>numeric(19,8)</c> for PostgreSQL.</summary>
public sealed class FxRate8ToDecimalConverter : ValueConverter<FxRate8, decimal>
{
    /// <summary>Initialises the converter.</summary>
    public FxRate8ToDecimalConverter()
        : base(value => value.Value, stored => FxRate8.FromDecimal(stored))
    {
    }
}

/// <summary>Maps <see cref="Ulid"/> to its 26-character text form (<c>08</c> §5.4).</summary>
public sealed class UlidToStringConverter : ValueConverter<Ulid, string>
{
    /// <summary>Initialises the converter.</summary>
    public UlidToStringConverter()
        : base(value => value.Value, stored => Ulid.Parse(stored))
    {
    }
}
