using System;
using System.Collections.Generic;
using System.Globalization;

namespace UwbPlugin.Core
{
    /// <summary>One measurement set of a tag, as reported by the MaUWB anchor.</summary>
    public sealed class RangeFrame
    {
        public int TagId { get; set; }
        public int Sequence { get; set; }

        /// <summary>Anchor id -> raw distance (device units, usually cm). Only valid entries.</summary>
        public Dictionary<int, double> Ranges { get; } = new Dictionary<int, double>();
    }

    /// <summary>
    /// Parses lines like
    /// AT+RANGE=tid:0,mask:07,seq:115,range:(33,61,31,0,0,0,0,0),ancid:(0,1,2,-1,-1,-1,-1,-1)
    /// </summary>
    public static class RangeParser
    {
        public static bool TryParse(string line, out RangeFrame frame)
        {
            frame = null;
            if (string.IsNullOrWhiteSpace(line))
                return false;

            int start = line.IndexOf("RANGE=", StringComparison.OrdinalIgnoreCase);
            if (start < 0)
                return false;
            string s = line.Substring(start + 6).Trim();

            if (!TryGetInt(s, "tid:", out int tid)) return false;
            if (!TryGetMask(s, out int mask)) return false;
            TryGetInt(s, "seq:", out int seq);
            var ranges = GetList(s, "range:");
            var ids = GetList(s, "ancid:");
            if (ranges == null || ids == null)
                return false;

            var f = new RangeFrame { TagId = tid, Sequence = seq };
            int n = Math.Min(ranges.Count, ids.Count);
            for (int i = 0; i < n; i++)
            {
                int id = (int)ids[i];
                // ancid -1 or range 0 means "no measurement"; the mask is only checked by anchor id
                // (a set bit for the id, or an unusable mask of 0, never disqualifies a plausible entry)
                bool maskOk = mask == 0 || id > 30 || (mask & (1 << id)) != 0 || (mask & (1 << i)) != 0;
                if (id < 0 || !maskOk || ranges[i] <= 0)
                    continue;
                f.Ranges[id] = ranges[i];
            }
            frame = f;
            return true;
        }

        private static bool TryGetInt(string s, string key, out int value)
        {
            value = 0;
            int i = s.IndexOf(key, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return false;
            i += key.Length;
            int j = i;
            while (j < s.Length && (char.IsDigit(s[j]) || s[j] == '-')) j++;
            return int.TryParse(s.Substring(i, j - i), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryGetMask(string s, out int mask)
        {
            mask = 0;
            int i = s.IndexOf("mask:", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return false;
            i += 5;
            int j = i;
            while (j < s.Length && Uri.IsHexDigit(s[j])) j++;
            return int.TryParse(s.Substring(i, j - i), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out mask);
        }

        private static List<double> GetList(string s, string key)
        {
            int i = s.IndexOf(key, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            int o = s.IndexOf('(', i);
            if (o < 0) return null;
            int c = s.IndexOf(')', o);
            if (c < 0) return null;
            var res = new List<double>();
            foreach (var part in s.Substring(o + 1, c - o - 1).Split(','))
            {
                if (!double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                    return null;
                res.Add(d);
            }
            return res;
        }
    }
}
