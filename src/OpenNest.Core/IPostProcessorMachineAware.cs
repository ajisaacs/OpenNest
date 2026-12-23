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
        /// The profile the nest names (<see cref="Nest.CutProcess"/>) when the machine's thickness
        /// has no such profile, so the post must refuse rather than cut with another; blank otherwise.
        /// </summary>
        public string MissingCutProfile { get; init; } = "";

        /// <summary>
        /// The refusal for <see cref="MissingCutProfile"/> in <paramref name="nest"/>, or null when
        /// the nest's profile is on file. Every post that reads profiles throws it before writing.
        /// </summary>
        public string MissingCutProfileMessage(Nest nest) => string.IsNullOrEmpty(MissingCutProfile) ? null
            : $"The nest is cut with \"{MissingCutProfile}\", which the machine has no cut profile for in "
                + $"{nest?.Material?.Name} {nest?.Thickness:0.####}. Pick another in Nest > Edit or the status bar, "
                + "or add the profile to the thickness in Tools > Machine Configuration.";
    }

    /// <summary>
    /// A machine's cut profile as a post reads it: what is loaded on the head, the assist gas and
    /// the control's cut library for it (blank to look it up as without a profile).
    /// </summary>
    public sealed record PostCutProfile(string Name, string Lens, string Nozzle, string AssistGas, string Library);
}
