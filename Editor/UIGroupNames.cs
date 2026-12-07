using System.Collections.Generic;
using System.Globalization;

namespace RiseOn.UI.Editor {
    /// <summary>Shared by the settings validator and generator; escaped identifiers and reserved enum names are excluded.</summary>
    internal static class UIGroupNames {
        private static readonly HashSet<string> reserved = new(("abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while __arglist __makeref __reftype __refvalue UIGroup value__").Split(' '));

        internal static bool Valid(string name) {
            if (string.IsNullOrEmpty(name) || reserved.Contains(name)) return false;
            for (var i = 0; i < name.Length; i++) {
                var c = name[i];
                if (c is '_' || char.IsLetter(c) || char.GetUnicodeCategory(c) is UnicodeCategory.LetterNumber) continue;
                if (i > 0 && char.GetUnicodeCategory(c) is UnicodeCategory.DecimalDigitNumber or UnicodeCategory.ConnectorPunctuation or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark) continue;
                return false;
            }
            return true;
        }
    }
}