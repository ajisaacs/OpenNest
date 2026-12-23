using System.Collections.Generic;

namespace OpenNest
{
    /// <summary>
    /// A way of cutting a nest that a post offers, such as an amperage: the key a nest stores in
    /// <see cref="Nest.CutProcess"/> and the text the user picks.
    /// </summary>
    public sealed record PostProcessChoice(string Key, string Text);

    /// <summary>
    /// What a post's process cuts with, so planning and cut times use the values the program
    /// runs at: the kerf in the nest's units, feeds as <see cref="CutParameters.Feedrate"/> takes
    /// them (in/min or mm/s) and the pierce time in seconds; null where the post leaves the value to the control.
    /// </summary>
    public sealed record PostProcessRates(double? Kerf, double? Feedrate, double? HoleFeedrate, double? PierceSeconds);

    /// <summary>
    /// A post with more than one process for some materials and thicknesses, which a nest can
    /// choose between (<see cref="Nest.CutProcess"/>).
    /// </summary>
    public interface IPostProcessChoices
    {
        /// <summary>
        /// The processes for a material and thickness, the one posted when the nest chooses none
        /// first; empty when there is none.
        /// </summary>
        IReadOnlyList<PostProcessChoice> ProcessChoices(string material, double thickness, Units units);

        /// <summary>
        /// The rates of the process with <paramref name="key"/> (blank for the default); null when
        /// the post has no such process.
        /// </summary>
        PostProcessRates ProcessRates(string material, double thickness, Units units, string key) => null;
    }
}
