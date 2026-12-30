using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>A trivial loadable asset for ref-count tests (instantiable, distinct instance ids).</summary>
    internal sealed class TestAsset : ScriptableObject { }

    /// <summary>
    /// In-memory <see cref="IAssetSource"/> double: resolves only addresses it was given, records load
    /// calls and releases, so AssetManager/AssetLoader ref-count behavior is observable without bundles.
    /// </summary>
    internal class FakeAssetSource : IAssetSource
    {
        public readonly Dictionary<string, Object> Map = new Dictionary<string, Object>();
        public readonly List<string> Released = new List<string>();
        public UniTask Gate = UniTask.CompletedTask; // every load waits for it
        public System.Exception Error;               // and then fails with it, when there is one
        public System.Exception ReleaseError;        // every release fails with it, when there is one
        public int LoadCalls;

        public async UniTask<T> LoadAsync<T>(AssetAddress address) where T : Object
        {
            LoadCalls++;
            await Gate;
            if (Error != null) throw Error;
            Map.TryGetValue(address.Value, out var asset);
            return asset as T;
        }

        public void Release(AssetAddress address)
        {
            Released.Add(address.Value);
            if (ReleaseError != null) throw ReleaseError;
        }

        public TestAsset Add(string address)
        {
            var asset = ScriptableObject.CreateInstance<TestAsset>();
            asset.name = address;
            Map[address] = asset;
            return asset;
        }
    }

    /// <summary>A source that takes its time to close, and can fail with it.</summary>
    internal sealed class FakeClosableSource : FakeAssetSource, IClosableAssetSource
    {
        public UniTask Closing = UniTask.CompletedTask;
        public System.Exception ClosingError;

        public string ReasonToStayOpen => null;

        public async UniTask CloseAsync()
        {
            await Closing;
            if (ClosingError != null) throw ClosingError;
        }
    }

    /// <summary>A source whose catalog has every address. What it does not have is a mistake, and it says so.</summary>
    internal sealed class FakeKnowingSource : FakeAssetSource, IExplainingAssetSource
    {
        private readonly string _name;

        public FakeKnowingSource(string name) { _name = name; }

        public async UniTask<T> LoadAsync<T>(AssetAddress address, System.Action<System.Exception> missed) where T : Object
        {
            var asset = await LoadAsync<T>(address);
            if (asset == null) missed(new ContentDeliveryException($"{_name} has lost it"));
            return asset;
        }
    }

    /// <summary>
    /// Every warning and error in the log until it is disposed. None of them fails the test: it has to look at them itself.
    /// </summary>
    internal sealed class HeardInTheLog : System.IDisposable
    {
        public readonly List<string> Texts = new List<string>();
        public readonly List<string> Stacks = new List<string>();
        public readonly List<LogType> Types = new List<LogType>();

        public HeardInTheLog()
        {
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += Hear;
        }

        public void Dispose()
        {
            Application.logMessageReceived -= Hear;
            LogAssert.ignoreFailingMessages = false;
        }

        private void Hear(string text, string stack, LogType type)
        {
            if (type == LogType.Log) return;
            Texts.Add(text);
            Stacks.Add(stack);
            Types.Add(type);
        }
    }

    /// <summary>What <see cref="AssetManager.LoadFailed"/> says from here on, a line for each time.</summary>
    internal sealed class HeardFailures : List<string>
    {
        public HeardFailures() => AssetManager.LoadFailed += (address, reason) =>
            Add($"{address.Value}: {(reason == null ? "nobody has it" : reason.Message)}");
    }

    /// <summary>What more than one test class needs.</summary>
    internal static class TestTools
    {
        /// <summary>The start of an app registers its source and the hook for atlases, and both would stay for the other tests.</summary>
        public static void ForgetTheApp()
        {
            AssetManager.ResetForTests();
            SpriteAtlasBinder.Disable();
        }

        /// <summary>Unity opens a bundle only while no other one of the same name is open. It is closed again.</summary>
        public static void AssertUnityOpens(string file, string what)
        {
            var bundle = AssetBundle.LoadFromFile(file);
            Assert.IsNotNull(bundle, what);
            bundle.Unload(true);
        }

        /// <summary>Waits until it has failed, and returns the error.</summary>
        public static async UniTask<System.Exception> ErrorOf(UniTask work)
        {
            try { await work; }
            catch (System.Exception e) { return e; }
            Assert.Fail("it did not fail");
            return null;
        }

        public static UniTask<System.Exception> ErrorOf<T>(AsyncAssetLoadHandle<T> load) where T : Object
        {
            async UniTask End() => await load;
            return ErrorOf(End());
        }

        /// <summary>A place outside of the project that no other run has.</summary>
        public static string NewPlace(string name) =>
            Path.Combine(Application.temporaryCachePath, "pf_cd_" + name + "_" + System.Guid.NewGuid().ToString("N"));
    }

    /// <summary>Wraps a transport and records the order of fetches, so a test can assert provisioning sequence.</summary>
    internal sealed class RecordingTransport : IDownloadTransport
    {
        private readonly IDownloadTransport _inner;
        public readonly List<string> Fetches = new List<string>(); // URLs, in call order

        public RecordingTransport(IDownloadTransport inner) { _inner = inner; }

        public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default)
        {
            Fetches.Add(url);
            return _inner.DownloadBytesAsync(url, cancellationToken);
        }

        public Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default)
        {
            Fetches.Add(url);
            return _inner.DownloadToFileAsync(url, destinationPath, cancellationToken);
        }

        /// <summary>Index of the first fetch whose URL ends with <paramref name="hash"/> (content-addressed name), or -1.</summary>
        public int IndexOfHash(string hash)
        {
            for (int i = 0; i < Fetches.Count; i++)
                if (Fetches[i].EndsWith(hash, System.StringComparison.Ordinal)) return i;
            return -1;
        }
    }

    /// <summary>Hands on what it hears, at once and on the same thread.</summary>
    internal sealed class Listener<T> : System.IProgress<T>
    {
        private readonly System.Action<T> _hear;
        public Listener(System.Action<T> hear) { _hear = hear; }
        public void Report(T progress) => _hear(progress);
    }

    /// <summary>A device with so much room.</summary>
    internal sealed class FakeDiskSpace : IDiskSpace
    {
        public long Free;

        public bool TryGetFree(string folder, out long bytes)
        {
            bytes = Free;
            return true;
        }
    }

    /// <summary>An <see cref="IAssetSource"/> whose load always throws — to exercise the Failed+Error path.</summary>
    internal sealed class ThrowingAssetSource : IAssetSource
    {
        public UniTask<T> LoadAsync<T>(AssetAddress address) where T : Object =>
            throw new System.InvalidOperationException("source failure for " + address.Value);

        public void Release(AssetAddress address) { }
    }
}
