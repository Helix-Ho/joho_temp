using Xunit;

namespace Joho.Tests;

public class InfoTests
{
    [Fact]
    public void SchemaVersionIsPositive() => Assert.True(JohoInfo.SchemaVersion >= 1);
}
