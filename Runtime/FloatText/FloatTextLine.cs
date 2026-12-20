using System;
using UnityEngine;

namespace RiseOn.UI {
    /// <summary>One line of a FloatText block. Offset uses layer canvas units; delay uses the root's unscaled clock.</summary>
    public readonly struct FloatTextLine {
        public readonly string text;
        public readonly Vector2 offset;
        public readonly float delay;
        public readonly FloatTextStyle style;

        /// <param name="style">Optional per-line appearance and timing; null uses the block style.</param>
        public FloatTextLine(string text, Vector2 offset = default, float delay = 0, FloatTextStyle style = null) {
            if (!float.IsFinite(delay) || delay < 0) throw new ArgumentOutOfRangeException(nameof(delay));
            if (!float.IsFinite(offset.x) || !float.IsFinite(offset.y)) throw new ArgumentOutOfRangeException(nameof(offset));
            this.text = text ?? string.Empty;
            this.offset = offset;
            this.delay = delay;
            this.style = style;
        }
    }
}