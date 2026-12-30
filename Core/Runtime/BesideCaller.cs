using System;
using System.Threading;
using System.Threading.Tasks;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// Work that takes longer than a frame, like the hashes of large files. The thread of the caller may be the one that draws,
    /// so it is done on another one.
    /// </summary>
    internal static class BesideCaller
    {
        public static Task RunAsync(Action work, CancellationToken cancellationToken)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            work(); // a browser has no other thread, a Task.Run would never end there
            return Task.CompletedTask;
#else
            return Task.Run(work, cancellationToken);
#endif
        }
    }
}
