using Clinic.Infrastructure.Data;
using Xunit;

namespace Clinic.Tests;

public sealed class FinanceRepositoryTests
{
    [Fact]
    public void AmountsAreStoredAsIntegerMinorUnits()
    {
        Assert.Equal(12550L, SqliteFinanceRepository.ToMinorUnits(125.50m));
        Assert.Equal(100L, SqliteFinanceRepository.ToMinorUnits(1.00m));
        Assert.Equal(1L, SqliteFinanceRepository.ToMinorUnits(0.01m));
    }

    [Fact]
    public void ZeroOrNegativeAmountsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SqliteFinanceRepository.ToMinorUnits(0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => SqliteFinanceRepository.ToMinorUnits(-1m));
    }

    [Fact]
    public void MoreThanTwoDecimalPlacesAreRejected()
    {
        Assert.Throws<ArgumentException>(() => SqliteFinanceRepository.ToMinorUnits(1.005m));
    }
}
