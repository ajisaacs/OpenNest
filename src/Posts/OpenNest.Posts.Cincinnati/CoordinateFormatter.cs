namespace OpenNest.Posts.Cincinnati
{
    public sealed class CoordinateFormatter
    {
        private readonly int _accuracy;
        private readonly string _format;

        public CoordinateFormatter(int accuracy)
        {
            _accuracy = accuracy;
            _format = "0." + new string('#', accuracy);
        }

        /// <summary>The value a coordinate is posted as.</summary>
        public double Round(double value) => System.Math.Round(value, _accuracy);

        public string FormatCoord(double value)
        {
            var rounded = Round(value);

            // A tiny negative value rounds to -0, which .NET formats as "-0"; post plain 0.
            if (rounded == 0)
                rounded = 0;

            return rounded.ToString(_format, System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Makes <paramref name="text"/> safe inside an NC comment: the control ends a comment
        /// at the first ')' (EM-574 p.7-159) and reads ASCII text only (p.7-158), so '(' and ')'
        /// become '[' and ']' and any other non-printable-ASCII character becomes '?'.
        /// </summary>
        public static string CommentText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text ?? "";

            var sb = new System.Text.StringBuilder(text.Length);
            foreach (var rune in text.EnumerateRunes())
            {
                var c = rune.Value;
                sb.Append(
                    c == '(' ? '['
                    : c == ')' ? ']'
                    : c >= 0x20 && c < 0x7F ? (char)c
                    : '?'
                );
            }
            return sb.ToString();
        }

        public static string Comment(string text) => $"( {CommentText(text)} )";

        public static string InlineComment(string text) => $"({CommentText(text)})";
    }
}
