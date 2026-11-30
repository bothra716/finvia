using Finvia.Persistence;

namespace Finvia.IntegrationTests;

public sealed class PersistenceConfigurationTests
{
    [Fact]
    public void The_approved_stack_offers_exactly_two_providers()
    {
        Assert.Equal(
            [PersistenceProvider.Sqlite, PersistenceProvider.PostgreSql],
            Enum.GetValues<PersistenceProvider>());
    }

    [Theory]
    [InlineData("data")]
    [InlineData("")]
    public void A_missing_or_relative_data_directory_is_refused(string directory)
    {
        Assert.Throws<ArgumentException>(
            () => new PersistenceConfiguration(PersistenceProvider.Sqlite, directory));
    }

    [Fact]
    public void An_absolute_data_directory_is_accepted()
    {
        var directory = Path.Combine(Path.GetTempPath(), "finvia");

        var configuration = new PersistenceConfiguration(PersistenceProvider.PostgreSql, directory);

        Assert.Equal(PersistenceProvider.PostgreSql, configuration.Provider);
        Assert.Equal(directory, configuration.DataDirectory);
    }
}
