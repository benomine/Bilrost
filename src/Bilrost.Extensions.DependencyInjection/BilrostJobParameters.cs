using System.Globalization;

namespace Bilrost.Extensions.DependencyInjection;

/// <summary>
/// Parses a Spring-style parameter string such as <c>run.id=1 file=orders.csv</c>
/// (space- or semicolon-separated <c>key=value</c> pairs) into <see cref="JobParameters"/>.
/// Values are typed by scan: integer first, then double, then string; comparisons are
/// ordinal because the build runs with <c>InvariantGlobalization</c>.
/// </summary>
internal static class BilrostJobParameters
{
    public static JobParameters Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return JobParameters.Empty;
        }

        var builder = new JobParametersBuilder();
        var span = text.AsSpan();
        while (span.Length > 0)
        {
            int separator = span.IndexOfAny(' ', ';');
            int length = separator >= 0 ? separator : span.Length;
            var pair = span[..length];
            span = separator >= 0 ? span[(separator + 1)..] : [];
            int equals = pair.IndexOf('=');
            if (equals <= 0)
            {
                continue;
            }

            string key = pair[..equals].ToString();
            var value = pair[(equals + 1)..];
            if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long longValue))
            {
                builder.AddLong(key, longValue);
            }
            else if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double doubleValue))
            {
                builder.AddDouble(key, doubleValue);
            }
            else
            {
                builder.AddString(key, value.ToString());
            }
        }

        return builder.ToJobParameters();
    }
}