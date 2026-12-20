using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RiseOn.UI.Editor {
    /// <summary>The generator's additionalfile is the sole published identity catalog.</summary>
    internal static class UIGroupPublication {
        internal static List<(int Number, string Name)> Read(string path, bool floatText) {
            var groups = new List<(int Number, string Name)>();
            if (!File.Exists(path)) return groups;
            var names = new HashSet<string>(StringComparer.Ordinal);
            var numbers = new HashSet<int>();
            foreach (var line in File.ReadLines(UIFilePath.ForIO(path))) {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var parts = line.Trim().Split(' ');
                if (parts.Length is not 2 || !int.TryParse(parts[0], out var number) || number <= 0
                    || !UIGroupNames.Valid(parts[1]) || floatText && parts[1] is "None" or "FloatTextGroup"
                    || !numbers.Add(number) || !names.Add(parts[1]))
                    throw new InvalidOperationException($"{path} contains an invalid published identity. Apply all groups to regenerate it.");
                groups.Add((number, parts[1]));
            }
            return groups;
        }

        internal static bool IsCurrent(string path, IEnumerable<(int Number, string Name)> current, bool floatText, int? number = null) {
            try {
                var published = Read(path, floatText).AsEnumerable();
                if (number is { } selected) {
                    current = current.Where(group => group.Number == selected);
                    published = published.Where(group => group.Number == selected);
                }
                return current.OrderBy(group => group.Number).SequenceEqual(published.OrderBy(group => group.Number));
            } catch (InvalidOperationException) { return false; }
        }

        internal static List<(int Number, string Name)> Output(string path, IEnumerable<(int Number, string Name)> current, bool floatText, int? number) {
            if (number is not { } selected) return current.ToList();
            var output = Read(path, floatText);
            output.RemoveAll(group => group.Number == selected);
            output.AddRange(current.Where(group => group.Number == selected));
            return output;
        }

        internal static string RevertProblem(string path, bool floatText) {
            try { Read(path, floatText); return null; }
            catch (InvalidOperationException error) { return error.Message; }
        }
    }
}