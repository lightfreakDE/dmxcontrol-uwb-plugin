using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace UwbPlugin.Core
{
    public enum EModuleRole
    {
        Tag = 0,
        Anchor = 1
    }

    /// <summary>The settings of a MaUWB module (AT command manual V1.1.1).</summary>
    public sealed class ModuleSettings
    {
        public const int MAX_TAG_ID = 63;
        /// <summary>A range report has eight anchor slots, so the plugin works with anchor 0..7.</summary>
        public const int MAX_ANCHOR_ID = 7;
        public const int MAX_TAG_CAPACITY = 64;

        /// <summary>-1 = not set yet.</summary>
        public int Id = -1;
        /// <summary>-1 = not set yet.</summary>
        public int Role = -1;
        /// <summary>0 = 850K, 1 = 6.8M. Has to be the same on all devices.</summary>
        public int Rate = 1;
        public int Filter = 1;

        /// <summary>Tag capacity, slot time and extended packets; has to be the same on all devices. null = unknown.</summary>
        public int? Capacity;
        public int SlotMs = 10;
        public int ExtendedMode;

        public string Version = string.Empty;

        public ModuleSettings Copy() => (ModuleSettings)MemberwiseClone();

        /// <returns>what is wrong with the settings, or null when they can be written.</returns>
        public string Validate()
        {
            if (Role != (int)EModuleRole.Tag && Role != (int)EModuleRole.Anchor)
                return "Bitte Tag oder Anker wählen.";
            bool tag = Role == (int)EModuleRole.Tag;
            int max = tag ? MAX_TAG_ID : MAX_ANCHOR_ID;
            if (Id < 0 || Id > max)
                return (tag ? "Die Nummer eines Tags" : "Die Nummer eines Ankers") + " muss zwischen 0 und " + max + " liegen.";
            if (Rate < 0 || Rate > 1 || Filter < 0 || Filter > 1)
                return "Datenrate und Filter müssen 0 oder 1 sein.";
            if (Capacity.HasValue)
            {
                if (Capacity < 1 || Capacity > MAX_TAG_CAPACITY)
                    return "Die Tag-Kapazität muss zwischen 1 und " + MAX_TAG_CAPACITY + " liegen.";
                int minimum = Rate == 1 ? 10 : 15;
                if (SlotMs < minimum)
                    return "Die Slotzeit muss bei dieser Datenrate mindestens " + minimum + " ms sein.";
                if (tag && Id >= Capacity)
                    return "Tag " + Id + " braucht eine Kapazität von mindestens " + (Id + 1) + " (auf allen Geräten gleich).";
            }
            return null;
        }
    }

    /// <summary>A line based connection to one module (a serial port, or a fake in the tests).</summary>
    public interface IModuleLink
    {
        void WriteLine(string line);

        /// <returns>the next received line, or null when nothing arrived within the timeout.</returns>
        string ReadLine(int timeoutMs);

        /// <summary>Waits for the module to come back after a restart (a native USB port may disappear meanwhile).</summary>
        void Restarted();
    }

    public sealed class ModuleException : Exception
    {
        public ModuleException(string message) : base(message)
        {
        }
    }

    /// <summary>Reads and writes the settings of a module with AT commands. Blocking: run it in the background.</summary>
    public sealed class ModuleConfigurator
    {
        private readonly IModuleLink link;
        private readonly Action<string> log;

        public ModuleConfigurator(IModuleLink link, Action<string> log = null)
        {
            this.link = link;
            this.log = log ?? (_ => { });
        }

        /// <summary>How long an answer may take.</summary>
        public int TimeoutMs { get; set; } = 1500;

        /// <summary>Attempts to talk to the module again after the restart.</summary>
        public int RestartAttempts { get; set; } = 5;

        public ModuleSettings Read()
        {
            var s = new ModuleSettings();

            var cfg = Numbers(Query("AT+GETCFG?", "AT+GETCFG="), 4)
                      ?? throw new ModuleException("Keine verständliche Antwort auf AT+GETCFG?. Richtiger Port? Spricht das Board AT-Befehle?");
            s.Id = cfg[0];
            s.Role = cfg[1];
            s.Rate = cfg[2];
            s.Filter = cfg[3];

            var cap = Numbers(Query("AT+GETCAP?", "AT+GETCAP="), 2);
            if (cap != null)
            {
                s.Capacity = cap[0];
                s.SlotMs = cap[1];
                s.ExtendedMode = cap.Length > 2 ? cap[2] : 0;
            }

            s.Version = Query("AT+GETVER?", "AT+GETVER=") ?? string.Empty;
            return s;
        }

        /// <summary>
        /// Writes the settings, saves them in the module, restarts it and reads them back.
        /// </summary>
        /// <param name="current">What the module had before: the capacity is only written when it changes.</param>
        public ModuleSettings Write(ModuleSettings wanted, ModuleSettings current)
        {
            string problem = wanted.Validate();
            if (problem != null)
                throw new ModuleException(problem);

            Command(string.Format(CultureInfo.InvariantCulture, "AT+SETCFG={0},{1},{2},{3}", wanted.Id, wanted.Role, wanted.Rate, wanted.Filter));

            if (wanted.Capacity.HasValue && (current == null || wanted.Capacity != current.Capacity
                                             || wanted.SlotMs != current.SlotMs || wanted.ExtendedMode != current.ExtendedMode))
                Command(string.Format(CultureInfo.InvariantCulture, "AT+SETCAP={0},{1},{2}", wanted.Capacity, wanted.SlotMs, wanted.ExtendedMode));

            Command("AT+SAVE");

            Send("AT+RESTART");
            link.Restarted();

            ModuleSettings after = null;
            for (int attempt = 1; after == null; attempt++)
            {
                try
                {
                    after = Read();
                }
                catch (ModuleException) when (attempt < RestartAttempts)
                {
                    // still booting
                }
            }

            if (after.Id != wanted.Id || after.Role != wanted.Role || after.Rate != wanted.Rate || after.Filter != wanted.Filter
                || (wanted.Capacity.HasValue && after.Capacity.HasValue && after.Capacity != wanted.Capacity))
                throw new ModuleException(string.Format(CultureInfo.CurrentCulture,
                    "Nach dem Neustart stehen andere Werte im Modul (Nummer {0}, Rolle {1}). Setzt ein eigenes Programm auf dem Board die Einstellungen beim Start neu? Dann muss es neu geflasht werden.",
                    after.Id, after.Role));
            return after;
        }

        private void Send(string command)
        {
            log(">> " + command);
            link.WriteLine(command);
        }

        /// <summary>Sends a command that answers with OK.</summary>
        private void Command(string command)
        {
            Send(command);
            var answer = WaitFor(l => l == "OK" || IsError(l));
            if (answer == null)
                throw new ModuleException("Keine Antwort auf " + command + ".");
            if (IsError(answer))
                throw new ModuleException("Das Modul lehnt " + command + " ab: " + answer);
        }

        /// <returns>the part after <paramref name="prefix"/>, or null without a usable answer.</returns>
        private string Query(string command, string prefix)
        {
            Send(command);
            var answer = WaitFor(l => l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || IsError(l));
            return answer == null || IsError(answer) ? null : answer.Substring(prefix.Length).Trim();
        }

        private static bool IsError(string line) => line.StartsWith("ERR", StringComparison.OrdinalIgnoreCase) || line.StartsWith("AT+ERR", StringComparison.OrdinalIgnoreCase);

        // range reports and boot messages arrive in between: they are skipped
        private string WaitFor(Func<string, bool> wanted)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < TimeoutMs)
            {
                string line = link.ReadLine((int)Math.Max(1, TimeoutMs - sw.ElapsedMilliseconds))?.Trim();
                if (string.IsNullOrEmpty(line))
                    continue;
                if (!line.StartsWith("AT+RANGE", StringComparison.Ordinal))
                    log("<< " + line);
                if (wanted(line))
                    return line;
            }
            return null;
        }

        private static int[] Numbers(string text, int atLeast)
        {
            if (text == null)
                return null;
            var parts = text.Split(',').Select(p => int.TryParse(p.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v) ? v : (int?)null).ToArray();
            return parts.Length >= atLeast && parts.All(p => p.HasValue) ? parts.Select(p => p.Value).ToArray() : null;
        }
    }
}
