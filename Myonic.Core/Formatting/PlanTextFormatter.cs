using System.Globalization;
using System.Text;

namespace Myonic.Core.Formatting;

public static class PlanTextFormatter
{
    public static string Format(int sets, int reps, int? repsMax, double? weight, double? rpe, double? rpeMax)
    {
        Span<char> buffer = stackalloc char[96];
        int pos = 0;

        if (!sets.TryFormat(buffer[pos..], out int written, provider: CultureInfo.InvariantCulture))
            return FormatFallback(sets, reps, repsMax, weight, rpe, rpeMax);
        pos += written;

        const string sepX = " × ";
        if (pos + sepX.Length >= buffer.Length) return FormatFallback(sets, reps, repsMax, weight, rpe, rpeMax);
        sepX.AsSpan().CopyTo(buffer[pos..]);
        pos += sepX.Length;

        if (!reps.TryFormat(buffer[pos..], out written, provider: CultureInfo.InvariantCulture))
            return FormatFallback(sets, reps, repsMax, weight, rpe, rpeMax);
        pos += written;

        if (repsMax.HasValue && repsMax.Value > reps)
        {
            if (pos + 1 >= buffer.Length) return FormatFallback(sets, reps, repsMax, weight, rpe, rpeMax);
            buffer[pos++] = '–';
            if (!repsMax.Value.TryFormat(buffer[pos..], out written, provider: CultureInfo.InvariantCulture))
                return FormatFallback(sets, reps, repsMax, weight, rpe, rpeMax);
            pos += written;
        }

        if (weight.HasValue && weight.Value > 0)
        {
            const string commaSpace = ", ";
            const string unitKg = " кг";
            if (pos + commaSpace.Length >= buffer.Length) return FormatFallback(sets, reps, repsMax, weight, rpe, rpeMax);
            commaSpace.AsSpan().CopyTo(buffer[pos..]);
            pos += commaSpace.Length;

            if (!weight.Value.TryFormat(buffer[pos..], out written, "0.##", CultureInfo.InvariantCulture))
                return FormatFallback(sets, reps, repsMax, weight, rpe, rpeMax);
            pos += written;

            if (pos + unitKg.Length >= buffer.Length) return FormatFallback(sets, reps, repsMax, weight, rpe, rpeMax);
            unitKg.AsSpan().CopyTo(buffer[pos..]);
            pos += unitKg.Length;
        }

        if (rpe.HasValue)
        {
            const string atPrefix = " @ ";
            if (pos + atPrefix.Length >= buffer.Length) return FormatFallback(sets, reps, repsMax, weight, rpe, rpeMax);
            atPrefix.AsSpan().CopyTo(buffer[pos..]);
            pos += atPrefix.Length;

            if (!rpe.Value.TryFormat(buffer[pos..], out written, "0.#", CultureInfo.InvariantCulture))
                return FormatFallback(sets, reps, repsMax, weight, rpe, rpeMax);
            pos += written;

            if (rpeMax.HasValue && rpeMax.Value > rpe.Value)
            {
                if (pos + 1 >= buffer.Length) return FormatFallback(sets, reps, repsMax, weight, rpe, rpeMax);
                buffer[pos++] = '–';
                if (!rpeMax.Value.TryFormat(buffer[pos..], out written, "0.#", CultureInfo.InvariantCulture))
                    return FormatFallback(sets, reps, repsMax, weight, rpe, rpeMax);
                pos += written;
            }
        }

        return new string(buffer[..pos]);
    }

    private static string FormatFallback(int sets, int reps, int? repsMax, double? weight, double? rpe, double? rpeMax)
    {
        var sb = new StringBuilder();
        sb.Append(sets);
        sb.Append(" × ");
        sb.Append(reps);
        if (repsMax.HasValue && repsMax.Value > reps)
        {
            sb.Append('–');
            sb.Append(repsMax.Value);
        }

        if (weight.HasValue && weight.Value > 0)
        {
            sb.Append(", ");
            sb.Append(weight.Value.ToString("0.##", CultureInfo.InvariantCulture));
            sb.Append(" кг");
        }

        if (rpe.HasValue)
        {
            sb.Append(" @ ");
            sb.Append(rpe.Value.ToString("0.#", CultureInfo.InvariantCulture));
            if (rpeMax.HasValue && rpeMax.Value > rpe.Value)
            {
                sb.Append('–');
                sb.Append(rpeMax.Value.ToString("0.#", CultureInfo.InvariantCulture));
            }
        }

        return sb.ToString();
    }
}
