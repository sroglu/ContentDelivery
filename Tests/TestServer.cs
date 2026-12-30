using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// A web server inside of the test, on a free port of this machine. It has the files that the test puts there, and it can be
    /// slow, fall silent or break off in the middle of an answer. It works beside the main thread.
    /// </summary>
    internal sealed class TestServer : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly CancellationTokenSource _closed = new CancellationTokenSource();
        private readonly Dictionary<string, File> _files = new Dictionary<string, File>();
        private readonly ConcurrentQueue<string> _asked = new ConcurrentQueue<string>();
        private int _calls, _running;

        private sealed class File
        {
            public byte[] Content;
            public int SilentAfter, BreaksAfter;
        }

        public readonly string Url; // ends with a slash

        // How it answers. A test sets this before it asks.
        public int BytesAtOnce = 1 << 16;
        public TimeSpan Pause;          // before each of these pieces
        public bool SaysLength = true;  // without it, nobody can see that an answer is not complete

        public int Calls => Volatile.Read(ref _calls);
        public int Running => Volatile.Read(ref _running);

        /// <summary>The paths that somebody has asked for since the last time, in the order in which they came.</summary>
        public List<string> TakeAsked()
        {
            var asked = new List<string>();
            while (_asked.TryDequeue(out string path)) asked.Add(path);
            return asked;
        }

        public TestServer()
        {
            // Between the question for a free port and its use somebody else can take it.
            for (int attempt = 1; ; attempt++)
            {
                Url = "http://127.0.0.1:" + FreePort() + "/";
                _listener = new HttpListener();
                _listener.Prefixes.Add(Url);
                try
                {
                    _listener.Start();
                    break;
                }
                catch (Exception) when (attempt < 5) { }
            }
            Task.Run(ListenAsync);
        }

        private static int FreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        /// <param name="silentAfter">So many bytes come, then no more, and the line stays open. With 0 there is no answer at all.</param>
        /// <param name="breaksAfter">So many bytes come, then the line is closed.</param>
        public void Put(string path, byte[] content, int silentAfter = int.MaxValue, int breaksAfter = int.MaxValue)
        {
            lock (_files) _files[path] = new File { Content = content, SilentAfter = silentAfter, BreaksAfter = breaksAfter };
        }

        private async Task ListenAsync()
        {
            while (!_closed.IsCancellationRequested)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch (Exception error)
                {
                    if (IsMistake(error)) Debug.LogException(error);
                    return;
                }
                _ = Task.Run(() => AnswerAsync(context));
            }
        }

        private async Task AnswerAsync(HttpListenerContext context)
        {
            Interlocked.Increment(ref _running);
            Interlocked.Increment(ref _calls);
            try
            {
                var response = context.Response;
                string path = context.Request.Url.AbsolutePath.Substring(1);
                _asked.Enqueue(path);
                File file;
                lock (_files) _files.TryGetValue(path, out file);
                if (file == null)
                {
                    response.StatusCode = 404;
                    response.Close(Encoding.UTF8.GetBytes("<html>There is no such file.</html>"), true);
                    return;
                }

                if (SaysLength) response.ContentLength64 = file.Content.Length;
                else response.SendChunked = true;
                int end = Math.Min(file.Content.Length, Math.Min(file.SilentAfter, file.BreaksAfter));
                for (int sent = 0; ;)
                {
                    if (sent >= file.SilentAfter) await Task.Delay(Timeout.Infinite, _closed.Token);
                    if (sent >= file.BreaksAfter)
                    {
                        response.Abort();
                        return;
                    }
                    if (sent == file.Content.Length) break;

                    await Task.Delay(Pause, _closed.Token);
                    int count = Math.Min(BytesAtOnce, end - sent);
                    await response.OutputStream.WriteAsync(file.Content, sent, count);
                    await response.OutputStream.FlushAsync();
                    sent += count;
                }
                response.Close();
            }
            catch (Exception error)
            {
                if (!IsMistake(error)) return;
                Debug.LogException(error);
                context.Response.Abort(); // or whoever asked waits for the rest
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }

        // Nobody waits for the server, so a mistake in it has to be in the log, where it fails the test. It is none when the test
        // is over, or when the one who asked has gone.
        private bool IsMistake(Exception error) => !_closed.IsCancellationRequested &&
            !(error is IOException || error is HttpListenerException || error is ObjectDisposedException);

        public void Dispose()
        {
            _closed.Cancel();
            _listener.Abort();
        }
    }
}
