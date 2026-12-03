using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace HourglassMulti
{
    /// <summary>
    /// Interpreta textos como "90 seconds", "5 min", "1h30m", "1:30", "25" (minutos),
    /// "until 17:30", "até 5pm", em inglês ou português.
    /// </summary>
    public static class TimeParser
    {
        static readonly Regex UnitRx = new Regex(@"(\d+(?:[.,]\d+)?)\s*([a-zçã]+)", RegexOptions.IgnoreCase);
        static readonly Regex ColonRx = new Regex(@"^(\d+):(\d{1,2})(?::(\d{1,2}))?$");
        static readonly Regex ClockRx = new Regex(@"^(\d{1,2})(?:[:h](\d{2}))?(?::(\d{2}))?\s*(am|pm|a|p)?$");

        static readonly string[] UntilPrefixes = { "until ", "till ", "til ", "at ", "até ", "ate ", "às ", "as ", "@" };

        static readonly Dictionary<string, double> Units = BuildUnits();

        static Dictionary<string, double> BuildUnits()
        {
            var d = new Dictionary<string, double>();
            foreach (var u in new[] { "s", "sec", "secs", "second", "seconds", "seg", "segs", "segundo", "segundos" }) d[u] = 1;
            foreach (var u in new[] { "m", "min", "mins", "minute", "minutes", "minuto", "minutos" }) d[u] = 60;
            foreach (var u in new[] { "h", "hr", "hrs", "hour", "hours", "hora", "horas" }) d[u] = 3600;
            foreach (var u in new[] { "d", "day", "days", "dia", "dias" }) d[u] = 86400;
            foreach (var u in new[] { "w", "wk", "week", "weeks", "semana", "semanas" }) d[u] = 604800;
            return d;
        }

        /// <summary>true para entradas do tipo "until 17:30" (um horário, não uma duração).</summary>
        public static bool IsClockTime(string text)
        {
            if (text == null) return false;
            string s = text.Trim().ToLowerInvariant();
            foreach (var p in UntilPrefixes) if (s.StartsWith(p)) return true;
            return false;
        }

        public static bool TryParse(string text, DateTime now, out TimeSpan result)
        {
            result = TimeSpan.Zero;
            if (text == null) return false;
            string s = text.Trim().ToLowerInvariant();
            if (s.Length == 0) return false;

            foreach (var p in UntilPrefixes)
            {
                if (s.StartsWith(p))
                    return TryParseClock(s.Substring(p.Length).Trim(), now, out result);
            }

            // número puro = minutos (como no Hourglass)
            double num;
            if (double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out num))
            {
                if (num <= 0) return false;
                result = TimeSpan.FromMinutes(num);
                return true;
            }

            // 1:30 = 1 min 30 s ; 1:02:03 = h:m:s
            Match m = ColonRx.Match(s);
            if (m.Success)
            {
                int a = int.Parse(m.Groups[1].Value), b = int.Parse(m.Groups[2].Value);
                if (m.Groups[3].Success)
                    result = new TimeSpan(a, b, int.Parse(m.Groups[3].Value));
                else
                    result = new TimeSpan(0, a, b);
                return result > TimeSpan.Zero;
            }

            // unidades: "1 hour 30 minutes", "1h30m", "2 min e 10 seg"
            MatchCollection mc = UnitRx.Matches(s);
            if (mc.Count == 0) return false;
            string leftover = UnitRx.Replace(s, " ");
            leftover = Regex.Replace(leftover, @"\b(and|e)\b|[,\s]", "");
            if (leftover.Length > 0) return false;

            double seconds = 0;
            foreach (Match um in mc)
            {
                double factor;
                if (!Units.TryGetValue(um.Groups[2].Value, out factor)) return false;
                seconds += double.Parse(um.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture) * factor;
            }
            if (seconds <= 0) return false;
            result = TimeSpan.FromSeconds(seconds);
            return true;
        }

        static bool TryParseClock(string s, DateTime now, out TimeSpan result)
        {
            result = TimeSpan.Zero;
            DateTime target;
            Match m = ClockRx.Match(s);
            if (m.Success)
            {
                int h = int.Parse(m.Groups[1].Value);
                int min = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
                int sec = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
                if (m.Groups[4].Success)
                {
                    bool pm = m.Groups[4].Value.StartsWith("p");
                    if (h < 1 || h > 12) return false;
                    if (h == 12) h = 0;
                    if (pm) h += 12;
                }
                if (h > 23 || min > 59 || sec > 59) return false;
                target = now.Date.Add(new TimeSpan(h, min, sec));
            }
            else if (!DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out target) &&
                     !DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out target))
            {
                return false;
            }
            while (target <= now) target = target.AddDays(1);
            result = target - now;
            return true;
        }

        static TimeSpan CeilSeconds(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = t.Negate();
            return TimeSpan.FromSeconds(Math.Ceiling(t.TotalSeconds - 0.0001));
        }

        static void AddPart(StringBuilder sb, long n, string unit)
        {
            if (n == 0) return;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(n).Append(' ').Append(unit);
            if (n != 1) sb.Append('s');
        }

        /// <summary>"1 hour 5 minutes 3 seconds"</summary>
        public static string FormatLong(TimeSpan t)
        {
            t = CeilSeconds(t);
            var sb = new StringBuilder();
            AddPart(sb, t.Days, "day");
            AddPart(sb, t.Hours, "hour");
            AddPart(sb, t.Minutes, "minute");
            AddPart(sb, t.Seconds, "second");
            return sb.Length == 0 ? "0 seconds" : sb.ToString();
        }

        /// <summary>"1:05:03" ou "5:03"</summary>
        public static string FormatShort(TimeSpan t)
        {
            t = CeilSeconds(t);
            long h = (long)t.TotalHours;
            if (h > 0) return string.Format("{0}:{1:00}:{2:00}", h, t.Minutes, t.Seconds);
            return string.Format("{0}:{1:00}", t.Minutes, t.Seconds);
        }
    }
}
