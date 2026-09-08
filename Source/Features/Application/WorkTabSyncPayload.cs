using System;
using System.IO;
using System.Text;

namespace Better_Work_Tab.Features.Application
{
    // Value-only wire boundary for the three application commands with wide baselines.
    // Fixed field order and binary numeric encoding do not depend on client culture.
    internal sealed class WorkTabSyncPayload
    {
        internal const byte Schedule = 1, Parent = 2, FullDay = 3;
        internal const int MaximumLength = 8192;
        internal long[] Numbers { get; private set; }
        internal string[] Names { get; private set; }
        internal int[][] Priorities { get; private set; }

        internal static string Encode(byte command, long[] numbers, string[] names, params int[][] priorities)
        {
            var value = new WorkTabSyncPayload { Numbers = numbers, Names = names, Priorities = priorities };
            if (!value.IsValid(command)) return null;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, new UTF8Encoding(false, true)))
            {
                writer.Write((byte)1);
                writer.Write(command);
                foreach (long number in numbers) writer.Write(number);
                foreach (string name in names)
                {
                    writer.Write(name != null);
                    if (name != null) writer.Write(name);
                }
                foreach (int[] hours in priorities)
                {
                    writer.Write(hours != null);
                    if (hours != null) foreach (int priority in hours) writer.Write(priority);
                }
                return Convert.ToBase64String(stream.ToArray());
            }
        }

        internal static bool TryDecode(string payload, byte command, out WorkTabSyncPayload value)
        {
            value = null;
            if (string.IsNullOrEmpty(payload) || payload.Length > MaximumLength ||
                command < Schedule || command > FullDay) return false;
            try
            {
                byte[] bytes = Convert.FromBase64String(payload);
                // Reject alternate whitespace/padding representations as well as trailing fields.
                if (!string.Equals(payload, Convert.ToBase64String(bytes), StringComparison.Ordinal)) return false;
                using (var stream = new MemoryStream(bytes, false))
                using (var reader = new BinaryReader(stream, new UTF8Encoding(false, true)))
                {
                    if (reader.ReadByte() != 1 || reader.ReadByte() != command) return false;
                    var decoded = new WorkTabSyncPayload
                    {
                        Numbers = new long[command == FullDay ? 11 : 8],
                        Names = new string[command == Parent ? 1 : 2],
                        Priorities = new int[command == Schedule ? 2 : 1][]
                    };
                    for (int i = 0; i < decoded.Numbers.Length; i++) decoded.Numbers[i] = reader.ReadInt64();
                    for (int i = 0; i < decoded.Names.Length; i++)
                    {
                        byte present = reader.ReadByte();
                        if (present > 1) return false;
                        if (present == 1) decoded.Names[i] = reader.ReadString();
                    }
                    for (int i = 0; i < decoded.Priorities.Length; i++)
                    {
                        byte present = reader.ReadByte();
                        if (present > 1) return false;
                        if (present == 0) continue;
                        var hours = new int[24];
                        for (int hour = 0; hour < hours.Length; hour++) hours[hour] = reader.ReadInt32();
                        decoded.Priorities[i] = hours;
                    }
                    if (stream.Position != stream.Length || !decoded.IsValid(command)) return false;
                    value = decoded;
                    return true;
                }
            }
            catch (Exception error) when (error is FormatException || error is IOException ||
                error is ArgumentException || error is OverflowException)
            {
                return false;
            }
        }

        private bool IsValid(byte command)
        {
            if (command < Schedule || command > FullDay || Numbers == null || Names == null || Priorities == null ||
                Numbers.Length != (command == FullDay ? 11 : 8) ||
                Names.Length != (command == Parent ? 1 : 2) ||
                Priorities.Length != (command == Schedule ? 2 : 1)) return false;
            int authorityIndex = command == Schedule ? 5 : command == Parent ? 3 : 9;
            for (int i = 0; i < Numbers.Length; i++)
                if (i != authorityIndex && (Numbers[i] < int.MinValue || Numbers[i] > int.MaxValue)) return false;
            foreach (string name in Names)
                if (name != null && (name.Length > 512 || name.IndexOf('\0') >= 0)) return false;
            if (Numbers[0] < -1) return false;
            if (command == Schedule && (Numbers[1] < 0 || Numbers[1] > 1 || Numbers[3] < 0 || Numbers[3] > 1))
                return false;
            if (command == Parent && (Numbers[0] < 0 || Numbers[2] < -1 || Numbers[2] >= 24)) return false;
            if (command == FullDay && (Numbers[7] < 0 || Numbers[7] > 1)) return false;
            for (int i = 0; i < Priorities.Length; i++)
            {
                int[] hours = Priorities[i];
                if (hours == null)
                {
                    if (command != Parent || Numbers[2] >= 0) return false;
                    continue;
                }
                if (hours.Length != 24) return false;
                foreach (int priority in hours) if (priority < 0) return false;
            }
            int maskIndex = command == Schedule ? 6 : command == Parent ? 7 : 10;
            for (int i = maskIndex; i < Numbers.Length; i++)
                if (Numbers[i] < 0 || Numbers[i] > 0xFFFFFF) return false;
            return true;
        }
    }
}
