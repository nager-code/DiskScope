namespace DiskScope.Core.Tests;

public sealed class SizeTextTests
{
    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(1, "1 byte")]
    [InlineData(1023, "1023 bytes")]
    [InlineData(1024, "1.0 KB")]
    [InlineData(1536 * 1024, "1.5 MB")]
    [InlineData(1024 * 1024 - 1, "1.0 MB")]
    [InlineData(5L << 40, "5.0 TB")]
    [InlineData(long.MaxValue, "8.0 EB")]
    public void Uses_the_unit_that_fits(long bytes, string expected) => Assert.Equal(expected, SizeText.Format(bytes));
}
