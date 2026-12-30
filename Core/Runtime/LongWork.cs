using System;
using System.Threading;
using System.Threading.Tasks;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// Hashing, unpacking and writing a large bundle takes longer than a frame, and the thread of the caller may be the one
    /// that draws.
    /// </summary>
    internal static class LongWork
    {
        public static Task RunBesideCaller(Action work, CancellationToken cancellationToken)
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
