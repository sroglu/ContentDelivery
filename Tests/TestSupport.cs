using System.Collections.Generic;
using Cysharp.Threading.Tasks;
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

        public bool IsClosed { get; private set; }

        public async UniTask CloseAsync()
        {
            IsClosed = true;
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
