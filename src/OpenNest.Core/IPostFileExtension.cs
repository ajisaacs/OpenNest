namespace OpenNest
{
    /// <summary>
    /// A post-processor whose machine expects programs under its own file extension. Front ends
    /// that name the program themselves ask <see cref="PostFileExtension.Of"/>.
    /// </summary>
    public interface IPostFileExtension
    {
        /// <summary>The extension its programs are saved with, with the dot, such as ".nc".</summary>
        string ProgramFileExtension { get; }
    }

    /// <summary>The file extension a post's programs are saved with.</summary>
    public static class PostFileExtension
    {
        /// <summary>The extension of a post that names none.</summary>
        public const string Default = ".cnc";

        /// <summary>
        /// The extension <paramref name="post"/> asks for, with the dot; <see cref="Default"/>
        /// when it asks for none.
        /// </summary>
        public static string Of(IPostProcessor post)
        {
            var extension = (post as IPostFileExtension)?.ProgramFileExtension?.Trim().TrimStart('.');
            return string.IsNullOrEmpty(extension) ? Default : "." + extension;
        }
    }
}
