using System;
using System.IO;

namespace OpenNest.Posts.HyperthermPhoenix
{
    /// <summary>
    /// Post-processor for the Hypertherm EDGE Pro / Phoenix control driving an HPR260XD plasma.
    /// </summary>
    public sealed class PhoenixPostProcessor : IPostProcessor
    {
        private const string NotYet = "The Hypertherm Phoenix post does not write programs yet.";

        public string Name => "Hypertherm Phoenix";

        public string Author => "OpenNest";

        public string Description => "Hypertherm EDGE Pro / Phoenix plasma control (HPR260XD)";

        public void Post(Nest nest, Stream outputStream) => throw new NotSupportedException(NotYet);

        public void Post(Nest nest, string outputFile) => throw new NotSupportedException(NotYet);
    }
}
