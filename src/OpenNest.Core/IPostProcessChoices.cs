using System.Collections.Generic;

namespace OpenNest
{
    /// <summary>
    /// A way of cutting a nest that a post offers, such as an amperage: the key a nest stores in
    /// <see cref="Nest.CutProcess"/> and the text the user picks.
    /// </summary>
    public sealed record PostProcessChoice(string Key, string Text);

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
    }
}
