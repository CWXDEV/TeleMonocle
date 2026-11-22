using System.Globalization;

namespace TeleMonocle.Core;

public static class MediaTime
{
    public static string Format(TimeSpan value) => value.ToString(value.Days == 0 ? @"hh\:mm\:ss\.fff" : @"d\.hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);

    public static TimeSpan Parse(string text)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && double.IsFinite(seconds) &&
            seconds >= TimeSpan.MinValue.TotalSeconds && seconds < TimeSpan.MaxValue.TotalSeconds)
            return TimeSpan.FromSeconds(seconds);
        if (TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out var time)) return time;
        throw new ArgumentException("Enter a timestamp as hh:mm:ss.fff, or a number of seconds.");
    }
}
