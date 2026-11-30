using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

internal static class GoogleCalendar
{
    internal static bool IsFeed(string value)
    {
        Uri uri;
        return Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Scheme == "https" &&
            uri.Host == "calendar.google.com" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
            uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
            Regex.IsMatch(uri.AbsolutePath, @"^/calendar/ical/[^/]+/private-[^/]+/basic\.ics$");
    }

    internal static string ReadUrl(string path)
    {
        if (!File.Exists(path)) return "";
        return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
    }

    internal static void SaveUrl(string path, string value)
    {
        if (value.Length == 0) { File.Delete(path); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp = path + ".tmp";
        File.WriteAllBytes(temp, ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
        if (File.Exists(path)) File.Replace(temp, path, null);
        else File.Move(temp, path);
    }

    internal static List<Entry> Download(string value, DateTime from, DateTime until)
    {
        if (!IsFeed(value)) throw new FormatException();
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var request = (HttpWebRequest)WebRequest.Create(value);
        request.AllowAutoRedirect = false;
        request.Timeout = 15000;
        request.ReadWriteTimeout = 15000;
        request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        using (var response = (HttpWebResponse)request.GetResponse())
        {
            if (response.StatusCode != HttpStatusCode.OK) throw new IOException();
            using (var stream = response.GetResponseStream())
            using (var data = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int size;
                while ((size = stream.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (data.Length + size > 16 * 1024 * 1024) throw new IOException();
                    data.Write(buffer, 0, size);
                }
                return Parse(Encoding.UTF8.GetString(data.ToArray()), from, until);
            }
        }
    }

    private sealed class Property
    {
        internal string Name, Header, Value;
    }

    private static IEnumerable<Property> Properties(string input)
    {
        input = Regex.Replace(input, @"\r?\n[ \t]", "");
        foreach (string line in input.Split('\n'))
        {
            var match = Regex.Match(line.TrimEnd('\r'), "^((?:[^:\"]|\"[^\"]*\")*):(.*)$");
            if (!match.Success) continue;
            string header = match.Groups[1].Value;
            yield return new Property { Header = header, Name = header.Split(';')[0], Value = match.Groups[2].Value };
        }
    }

    private static Property Get(List<Property> items, string name)
    {
        return items.FirstOrDefault(p => p.Name == name);
    }

    private static string Value(List<Property> items, string name)
    {
        var property = Get(items, name);
        return property == null ? "" : property.Value;
    }

    private static DateTime Stamp(string value)
    {
        return DateTime.ParseExact(value.TrimEnd('Z'), new[] { "yyyyMMdd", "yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm" },
            CultureInfo.InvariantCulture, DateTimeStyles.None);
    }

    private static TimeZoneInfo Zone(Property property)
    {
        if (property.Value.EndsWith("Z")) return TimeZoneInfo.Utc;
        string id = Regex.Match(property.Header, "(?:^|;)TZID=\"?([^\";]+)").Groups[1].Value;
        if (id.Length == 0) return TimeZoneInfo.Local;
        string windows;
        if (!ZoneNames.TryGetValue(id, out windows)) windows = id;
        try { return TimeZoneInfo.FindSystemTimeZoneById(windows); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.Local; }
    }

    private static readonly Dictionary<string, string> ZoneNames = new Dictionary<string, string> {
        { "Asia/Tokyo", "Tokyo Standard Time" }, { "Asia/Seoul", "Korea Standard Time" },
        { "Asia/Shanghai", "China Standard Time" }, { "Asia/Taipei", "Taipei Standard Time" },
        { "Asia/Hong_Kong", "China Standard Time" }, { "Asia/Kolkata", "India Standard Time" },
        { "Asia/Singapore", "Singapore Standard Time" }, { "Europe/London", "GMT Standard Time" },
        { "Europe/Paris", "Romance Standard Time" }, { "Europe/Berlin", "W. Europe Standard Time" },
        { "America/New_York", "Eastern Standard Time" }, { "America/Chicago", "Central Standard Time" },
        { "America/Denver", "Mountain Standard Time" }, { "America/Los_Angeles", "Pacific Standard Time" },
        { "Pacific/Honolulu", "Hawaiian Standard Time" }, { "Australia/Sydney", "AUS Eastern Standard Time" }
    };

    private static DateTime ToLocal(DateTime value, TimeZoneInfo zone)
    {
        if (zone.IsInvalidTime(value)) value = value.AddHours(1);
        return TimeZoneInfo.ConvertTime(value, zone, TimeZoneInfo.Local);
    }

    internal static List<Entry> Parse(string input, DateTime from, DateTime until)
    {
        if (!input.TrimStart('\uFEFF').StartsWith("BEGIN:VCALENDAR", StringComparison.Ordinal))
            throw new FormatException();
        var events = new List<List<Property>>();
        List<Property> current = null;
        int depth = 0;
        foreach (var property in Properties(input.TrimStart('\uFEFF')))
        {
            if (property.Name == "BEGIN" && property.Value == "VEVENT") { current = new List<Property>(); depth = 0; }
            else if (current != null)
            {
                if (property.Name == "END" && property.Value == "VEVENT")
                {
                    events.Add(current);
                    current = null;
                }
                else if (property.Name == "BEGIN") depth++;
                else if (property.Name == "END") depth--;
                else if (depth == 0) current.Add(property);
            }
        }
        var changes = new HashSet<string>(events.Select(e => EventKey(e, Get(e, "RECURRENCE-ID"))).Where(k => k != null));
        var result = new List<Entry>();
        foreach (var item in events)
        {
            if (Value(item, "STATUS") == "CANCELLED") continue;
            var startProperty = Get(item, "DTSTART");
            if (startProperty == null) continue;
            DateTime start = Stamp(startProperty.Value);
            bool allDay = startProperty.Value.Length == 8;
            TimeZoneInfo zone = Zone(startProperty);
            var endProperty = Get(item, "DTEND");
            TimeSpan duration = allDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
            if (endProperty != null)
            {
                DateTime end = Stamp(endProperty.Value);
                duration = allDay ? end - start : ToLocal(end, Zone(endProperty)) - ToLocal(start, zone);
            }
            else if (Get(item, "DURATION") != null)
                duration = System.Xml.XmlConvert.ToTimeSpan(Value(item, "DURATION"));
            var removed = new HashSet<DateTime>(Dates(item, "EXDATE", zone));
            string title = Regex.Replace(Value(item, "SUMMARY"), @"\\([nN,;\\])",
                m => m.Groups[1].Value.ToLowerInvariant() == "n" ? " " : m.Groups[1].Value);
            if (title.Length == 0) title = "（タイトルなし）";
            var rule = Value(item, "RRULE");
            IEnumerable<DateTime> dates = Occurrences(start, rule, zone, until.AddDays(2)).Concat(Dates(item, "RDATE", zone)).Distinct();
            foreach (DateTime occurrence in dates)
            {
                if (removed.Contains(occurrence)) continue;
                string key = Value(item, "UID") + "|" + (allDay ? occurrence : ToLocal(occurrence, zone)).Ticks;
                if (Get(item, "RECURRENCE-ID") == null && changes.Contains(key)) continue;
                DateTime local = allDay ? occurrence : ToLocal(occurrence, zone);
                DateTime end = local + duration;
                DateTime last = end > local ? end.AddTicks(-1).Date : local.Date;
                for (DateTime day = local.Date < from ? from : local.Date; day <= last && day < until; day = day.AddDays(1))
                {
                    result.Add(new Entry { Kind = "Google", Title = title, When = day == local.Date ? local : day,
                        AllDay = allDay, Continues = day > local.Date });
                }
            }
        }
        return result;
    }

    private static string EventKey(List<Property> item, Property recurrence)
    {
        if (recurrence == null) return null;
        DateTime date = Stamp(recurrence.Value);
        if (recurrence.Value.Length != 8) date = ToLocal(date, Zone(recurrence));
        return Value(item, "UID") + "|" + date.Ticks;
    }

    private static IEnumerable<DateTime> Dates(List<Property> item, string name, TimeZoneInfo zone)
    {
        foreach (var property in item.Where(p => p.Name == name))
            foreach (string value in property.Value.Split(','))
            {
                string stamp = value.Split('/')[0];
                DateTime date = Stamp(stamp);
                if (stamp.Length != 8)
                    date = TimeZoneInfo.ConvertTime(date, stamp.EndsWith("Z") ? TimeZoneInfo.Utc : Zone(property), zone);
                yield return date;
            }
    }

    private static IEnumerable<DateTime> Occurrences(DateTime start, string rule, TimeZoneInfo zone, DateTime until)
    {
        yield return start;
        if (rule.Length == 0 || start >= until) yield break;
        var parts = new Dictionary<string, string>();
        foreach (string pair in rule.Split(';'))
        {
            string[] fields = pair.Split('=');
            if (fields.Length == 2) parts[fields[0]] = fields[1];
        }
        Func<string, string> get = name => parts.ContainsKey(name) ? parts[name] : "";
        int interval, count;
        if (!int.TryParse(get("INTERVAL"), out interval) || interval < 1) interval = 1;
        if (!int.TryParse(get("COUNT"), out count)) count = int.MaxValue;
        string freq = get("FREQ");
        if (freq != "DAILY" && freq != "WEEKLY" && freq != "MONTHLY" && freq != "YEARLY") yield break;
        if (interval > 120000) yield break;
        string limit = get("UNTIL");
        DateTime stop = String.IsNullOrEmpty(limit) ? until : Stamp(limit);
        if (limit.EndsWith("Z")) stop = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(stop, DateTimeKind.Utc), zone);
        if (limit.Length == 8) stop = stop.AddDays(1).AddTicks(-1);
        stop = stop < until ? stop : until;

        string[] weekdays = get("BYDAY").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        int[] monthDays = Numbers(get("BYMONTHDAY"));
        int[] months = Numbers(get("BYMONTH"));
        int[] positions = Numbers(get("BYSETPOS"));
        string[] tokens = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };
        int weekStart = Array.IndexOf(tokens, get("WKST"));
        if (weekStart < 0) weekStart = 1;
        DateTime anchor = start.Date;
        if (freq == "WEEKLY") anchor = anchor.AddDays(-(((int)start.DayOfWeek - weekStart + 7) % 7));
        if (freq == "MONTHLY") anchor = new DateTime(start.Year, start.Month, 1);
        if (freq == "YEARLY") anchor = new DateTime(start.Year, 1, 1);

        int emitted = 1;
        for (DateTime period = anchor; period <= stop && emitted < count;)
        {
            DateTime next = freq == "YEARLY" ? period.AddYears(1) : freq == "MONTHLY" ? period.AddMonths(1)
                : period.AddDays(freq == "WEEKLY" ? 7 : 1);
            var matches = new List<DateTime>();
            for (DateTime d = period; d < next; d = d.AddDays(1))
            {
                if (months.Length != 0 && !months.Contains(d.Month)) continue;
                if (freq == "YEARLY" && months.Length == 0 && weekdays.Length == 0 && monthDays.Length == 0 && d.Month != start.Month) continue;
                int days = DateTime.DaysInMonth(d.Year, d.Month);
                if (monthDays.Length != 0 && !monthDays.Contains(d.Day) && !monthDays.Contains(d.Day - days - 1)) continue;
                if (weekdays.Length != 0)
                {
                    bool wholeYear = freq == "YEARLY" && months.Length == 0;
                    int day = wholeYear ? d.DayOfYear : d.Day;
                    int length = wholeYear ? (DateTime.IsLeapYear(d.Year) ? 366 : 365) : days;
                    if (!weekdays.Any(x => MatchDay(x, tokens[(int)d.DayOfWeek], day, length))) continue;
                }
                else if (freq == "WEEKLY" && d.DayOfWeek != start.DayOfWeek) continue;
                else if ((freq == "MONTHLY" || freq == "YEARLY") && monthDays.Length == 0 && d.Day != start.Day) continue;
                matches.Add(d.Add(start.TimeOfDay));
            }
            for (int i = 0; i < matches.Count && emitted < count; i++)
            {
                if (positions.Length != 0 && !positions.Contains(i + 1) && !positions.Contains(i - matches.Count)) continue;
                if (matches[i] <= start || matches[i] > stop) continue;
                emitted++;
                yield return matches[i];
            }
            try
            {
                period = freq == "YEARLY" ? period.AddYears(interval) : freq == "MONTHLY" ? period.AddMonths(interval)
                    : period.AddDays((freq == "WEEKLY" ? 7 : 1) * interval);
            }
            catch (ArgumentOutOfRangeException) { break; }
        }
    }

    private static bool MatchDay(string token, string weekday, int day, int length)
    {
        if (!token.EndsWith(weekday, StringComparison.Ordinal)) return false;
        if (token.Length == 2) return true;
        int ordinal;
        return int.TryParse(token.Substring(0, token.Length - 2), out ordinal) &&
            (ordinal == (day - 1) / 7 + 1 || ordinal == -((length - day) / 7 + 1));
    }

    private static int[] Numbers(string value)
    {
        return value.Split(',').Select(v => { int number; return int.TryParse(v, out number) ? number : 0; })
            .Where(n => n != 0).ToArray();
    }
}
