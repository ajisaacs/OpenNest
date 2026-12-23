using System;
using System.Text;

namespace OpenNest
{
    /// <summary>
    /// A post-processor that writes where a program came from in its header. A post sees only the
    /// nest, so the front end hands the source over before each post; without one, no line is written.
    /// </summary>
    public interface IPostProcessorSourceAware
    {
        /// <summary>Gives the post the source of <paramref name="nest"/>, for posts of that nest only.</summary>
        void UseSource(Nest nest, PostSource source);
    }

    /// <summary>What posted a program: the OpenNest version, the user and the nest's saved revision.</summary>
    /// <param name="Version">The OpenNest version, such as "0.9.1".</param>
    /// <param name="User">The Windows user who posted; blank to leave it out.</param>
    public sealed record PostSource(string Version, string User)
    {
        /// <summary>The nest server's revision of the nest; zero when it is not saved there.</summary>
        public int Revision { get; init; }

        /// <summary>Whether the nest changed since <see cref="Revision"/> was saved.</summary>
        public bool Edited { get; init; }

        /// <summary>
        /// The header comment's text, "OPENNEST 0.9.1 REV 12 EDITED BY PAT", without parentheses.
        /// CNC Dispatch reads this form, so keep the words and their order. The nest's name is not
        /// repeated: it is every program's first comment.
        /// </summary>
        public string Comment
        {
            get
            {
                var text = new StringBuilder("OPENNEST ").Append(Version);
                if (Revision > 0)
                    text.Append(" REV ").Append(Revision).Append(Edited ? " EDITED" : "");
                if (!string.IsNullOrWhiteSpace(User))
                    text.Append(" BY ").Append(User.Trim());
                return CommentSafe(text.ToString());
            }
        }

        // Nothing typed may close the comment or leave ASCII.
        private static string CommentSafe(string text)
        {
            var safe = new StringBuilder(text.Length);
            foreach (var c in text)
                safe.Append(c switch { '(' => '[', ')' => ']', < ' ' or > '~' => '-', _ => c });
            return safe.ToString();
        }
    }

    /// <summary>
    /// The source a post was handed for one nest. The nest is held weakly, so a post kept loaded does
    /// not keep a closed nest alive.
    /// </summary>
    public sealed class NestPostSource
    {
        private WeakReference<Nest> _nest;
        private PostSource _source;

        public void Use(Nest nest, PostSource source)
        {
            _nest = nest == null ? null : new WeakReference<Nest>(nest);
            _source = source;
        }

        /// <summary>The comment for <paramref name="nest"/>, or null when no source was handed for it.</summary>
        public string CommentFor(Nest nest) =>
            _nest != null && _nest.TryGetTarget(out var known) && ReferenceEquals(nest, known)
                ? _source?.Comment
                : null;
    }
}
