using FluentAria.Core.Formatting;
using Xunit;

namespace FluentAria.Core.Tests;

public sealed class FormatHelpersTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1048576, "1 MB")]
    [InlineData(1073741824, "1 GB")]
    [InlineData(-1, "0 B")]
    public void FormatsBytesWithHumanizer(long bytes, string expected) => Assert.Equal(expected, FormatHelpers.FormatBytes(bytes));

    [Fact]
    public void FormatsSpeedAndChineseEta()
    {
        Assert.Equal("1 KB/s", FormatHelpers.FormatSpeed(1024));
        Assert.Equal("—", FormatHelpers.FormatEta((long?)null));
        Assert.Equal("—", FormatHelpers.FormatEta(-1));
        Assert.Contains("小时", FormatHelpers.FormatEta(3660));
        Assert.Contains("分", FormatHelpers.FormatEta(3660));
    }
}
