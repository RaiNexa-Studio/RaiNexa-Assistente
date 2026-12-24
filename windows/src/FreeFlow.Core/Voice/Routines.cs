using System.Globalization;

namespace FreeFlow.Core.Voice;

public sealed record Routine(TimeOnly At, string Task);

/// <summary>Tasks Rainexa starts by itself every day, one per line: "08:00 | what to do".</summary>
public static class Routines
{
    public static IReadOnlyList<Routine> Parse(string text)
    {
        var routines = new List<Routine>();
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('|', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && parts[1].Length != 0 && TimeOnly.TryParseExact(parts[0], ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            {
                routines.Add(new Routine(at, parts[1]));
            }
        }

        return routines;
    }

    /// <summary>The first routine whose time fell between the two checks, so none runs twice or is replayed after a long sleep.</summary>
    public static Routine? Due(IEnumerable<Routine> routines, DateTime previous, DateTime now)
    {
        if (now - previous > TimeSpan.FromMinutes(10)) previous = now.AddMinutes(-1);
        return routines.FirstOrDefault(r => { var at = now.Date + r.At.ToTimeSpan(); return at > previous && at <= now; });
    }
}
