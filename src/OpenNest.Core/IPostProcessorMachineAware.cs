namespace OpenNest
{
    /// <summary>
    /// A post-processor that reads values the nest's machine holds for the nest's material and
    /// thickness. A post sees only the nest and never looks a machine up, so the front end hands
    /// the values over before each post.
    /// </summary>
    public interface IPostProcessorMachineAware
    {
        /// <summary>
        /// Gives the post the machine's values for <paramref name="nest"/>. They apply to posts of
        /// that nest only, until the next call.
        /// </summary>
        void UseMachineValues(Nest nest, PostMachineValues values);
    }

    /// <summary>
    /// What a nest's machine holds for the nest's material and thickness, as a post reads it.
    /// </summary>
    /// <param name="AssistGas">
    /// The assist gas of the nest's cut profile, else of the machine's thickness ("N2", "O2",
    /// "Air"); blank when the machine has none on file.
    /// </param>
    /// <param name="MaterialDensity">
    /// The material's density in pounds per cubic inch from the machine material catalogs; zero
    /// when none is on file.
    /// </param>
    public sealed record PostMachineValues(string AssistGas, double MaterialDensity)
    {
        /// <summary>No machine on file, or nothing on file for the nest's material.</summary>
        public static PostMachineValues None { get; } = new("", 0);

        /// <summary>
        /// The cut profile (lens, nozzle, gas) the nest is cut with; null when the machine's
        /// thickness has none. Its gas is <see cref="AssistGas"/> when it names one.
        /// </summary>
        public PostCutProfile CutProfile { get; init; }

        /// <summary>
        /// The profile the nest names (<see cref="Nest.CutProcess"/>) when the machine has no such
        /// profile for the nest's material, grade and thickness, so a laser post must refuse rather
        /// than cut with another; blank otherwise. Plasma posts read their own processes instead.
        /// </summary>
        public string MissingCutProfile { get; init; } = "";

        /// <summary>
        /// The numbers (from 1) of the nest's plates whose lead-ins were placed for another cut
        /// profile than the nest's; the pre-post checks warn of them.
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<int> PlatesWithOtherLeads { get; init; } = [];

        /// <summary>
        /// Whether the machine is marked as able to cut tread plate with the tread side up; the
        /// pre-post checks warn when it is not.
        /// </summary>
        public bool CutsTreadUp { get; init; }

        /// <summary>
        /// The refusal for <see cref="MissingCutProfile"/> in <paramref name="nest"/>, or null when
        /// the nest's profile is on file. Every post that reads profiles throws it before writing.
        /// </summary>
        public string MissingCutProfileMessage(Nest nest) =>
            string.IsNullOrEmpty(MissingCutProfile)
                ? null
                : $"The nest is cut with \"{MissingCutProfile}\", which the machine has no cut "
                    + $"profile for in {nest?.Material?.Name} {nest?.Thickness:0.####}. Pick another "
                    + "in Nest > Edit or the status bar, or add the profile to the thickness in "
                    + "Tools > Machine Configuration.";
    }

    /// <summary>
    /// A machine's cut profile as a post reads it: what is loaded on the head, the assist gas and
    /// the control's cut library for it (blank to look it up as without a profile).
    /// </summary>
    public sealed record PostCutProfile(
        string Name, string Lens, string Nozzle, string AssistGas, string Library)
    {
        /// <summary>
        /// What the operator loads, for a program comment ("LENS 7.5 NOZZLE 2.0 GAS O2"), with
        /// <paramref name="gas"/> as the gas posted; null when there is nothing to name. Typed
        /// parentheses become brackets and other non-printing or non-ASCII characters are dropped,
        /// so the note can never close the comment it is written in.
        /// </summary>
        public string OperatorNote(string gas)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrWhiteSpace(Lens))
                parts.Add($"LENS {Lens.Trim()}");
            if (!string.IsNullOrWhiteSpace(Nozzle))
                parts.Add($"NOZZLE {Nozzle.Trim()}");
            if (!string.IsNullOrWhiteSpace(gas))
                parts.Add($"GAS {gas.Trim()}");
            return parts.Count == 0 ? null : CommentSafe(string.Join(" ", parts));
        }

        private static string CommentSafe(string text)
        {
            var safe = new System.Text.StringBuilder(text.Length);
            foreach (var c in text)
            {
                if (c == '(')
                    safe.Append('[');
                else if (c == ')')
                    safe.Append(']');
                else if (c >= ' ' && c <= '~')
                    safe.Append(c);
            }
            return safe.ToString();
        }
    }
}
