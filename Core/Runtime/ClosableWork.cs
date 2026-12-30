using System;
using System.Threading;
using System.Threading.Tasks;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// The work that runs on something that can be closed for good. Closing asks all of it to stop, lets nothing new begin and
    /// waits for the last of it: what somebody works on just now cannot be taken away from him. All calls have to come from
    /// one thread.
    /// </summary>
    public sealed class ClosableWork
    {
        private readonly string _owner;
        private readonly CancellationTokenSource _closing = new CancellationTokenSource();
        private readonly TaskCompletionSource<bool> _ended = new TaskCompletionSource<bool>();
        private int _running;

        /// <param name="owner">The name of what is closed, for the error of those who come later.</param>
        public ClosableWork(string owner) { _owner = owner; }

        /// <summary>Is cancelled as soon as the closing begins. Work that waits for something passes it on.</summary>
        public CancellationToken Closing => _closing.Token;

        /// <summary>True from the call of <see cref="CloseAsync"/> on, also while the last work still runs.</summary>
        public bool IsClosed => _closing.IsCancellationRequested;

        /// <summary>Work begins. It has ended when the result is disposed.</summary>
        /// <exception cref="ObjectDisposedException">It is closed, or just being closed.</exception>
        public Running Begin()
        {
            if (IsClosed) throw new ObjectDisposedException(_owner, "It is closed. Nothing can be loaded from it any more.");
            _running++;
            return new Running(this);
        }

        /// <summary>Closes it. The task ends with the last work that runs. A second call waits for the same end.</summary>
        public Task CloseAsync()
        {
            _closing.Cancel();
            EndWhenNothingRuns();
            return _ended.Task;
        }

        private void EndWhenNothingRuns()
        {
            if (_running == 0 && IsClosed) _ended.TrySetResult(true);
        }

        /// <summary>One piece of work.</summary>
        public readonly struct Running : IDisposable
        {
            private readonly ClosableWork _work;

            internal Running(ClosableWork work) { _work = work; }

            public void Dispose()
            {
                _work._running--;
                _work.EndWhenNothingRuns();
            }
        }
    }
}
