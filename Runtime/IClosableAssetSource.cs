using Cysharp.Threading.Tasks;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// An <see cref="IAssetSource"/> that keeps files open and can be closed for good. Sources that keep none (Resources) do not
    /// implement it.
    /// </summary>
    public interface IClosableAssetSource : IAssetSource
    {
        /// <summary>Why it cannot be closed now, as a sentence that says what to do first. Null when it can.</summary>
        string ReasonToStayOpen { get; }

        /// <summary>True from the call of <see cref="CloseAsync"/> on. A closed source is never open again: make a new one.</summary>
        bool IsClosed { get; }

        /// <summary>
        /// Stops what still loads, waits for what cannot be stopped, and closes all files. The assets that somebody holds go on
        /// living, and giving them back later is allowed. Every load from now on fails with an error that says so.
        /// </summary>
        /// <exception cref="System.InvalidOperationException">There is a <see cref="ReasonToStayOpen"/>. Nothing has changed.</exception>
        UniTask CloseAsync();
    }
}
