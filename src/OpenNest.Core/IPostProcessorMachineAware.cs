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
    /// The assist gas of the machine's thickness ("N2", "O2", "Air"); blank when the machine has
    /// none on file.
    /// </param>
    /// <param name="MaterialDensity">
    /// The material's density in pounds per cubic inch from the machine material catalogs; zero
    /// when none is on file.
    /// </param>
    public sealed record PostMachineValues(string AssistGas, double MaterialDensity)
    {
        /// <summary>No machine on file, or nothing on file for the nest's material.</summary>
        public static PostMachineValues None { get; } = new("", 0);
    }
}
