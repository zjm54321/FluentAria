using System.Globalization;
using Humanizer;

namespace FluentAria.Core.Formatting;

public static class FormatHelpers
{
    private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-Hans");

    public static string FormatBytes(long bytes) => ByteSize.FromBytes(Math.Max(0, bytes)).ToString(bytes <= 0 ? "0.## B" : "0.##", Chinese);
    public static string FormatSpeed(long bytesPerSecond) => FormatBytes(bytesPerSecond) + "/s";
    public static string FormatEta(long? seconds) => seconds is null || seconds < 0
        ? "—" : FormatEta(TimeSpan.FromSeconds(seconds.Value));
    public static string FormatEta(TimeSpan time) => time < TimeSpan.Zero
        ? "—" : time.Humanize(precision: 2, culture: Chinese);
}
