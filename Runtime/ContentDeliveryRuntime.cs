using UnityEngine;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// The optional engine-lifecycle host for the content system's three frame/OS-driven concerns that no plain class can
    /// service on its own:
    /// <list type="bullet">
    /// <item>pumping the deferred-unload queue every frame (so <see cref="AssetManager.DeferredUnloadFrames"/> can
    /// release entries once their grace window elapses),</item>
    /// <item>forwarding <c>Application.lowMemory</c> to <see cref="AssetManager.HandleLowMemory"/> (release
    /// non-pinned residency + unused-asset sweep + GC under memory pressure), and</item>
    /// <item>telling the <see cref="ContentSession"/> that the app goes into the background, because a start that ends there
    /// says less against its content.</item>
    /// </list>
    /// A single hidden, <c>DontDestroyOnLoad</c> instance is created by <see cref="Install"/> (idempotent; the
    /// bootstrap and the session call it). It survives scene loads and is not required for immediate-unload use without a
    /// session — install it only when you enable deferred unload or want the low-memory hook.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ContentDeliveryRuntime : MonoBehaviour
    {
        private static ContentDeliveryRuntime s_instance;

        /// <summary>The app goes into the background (true) or is in front again (false).</summary>
        internal static event System.Action<bool> Paused = _ => { };

        /// <summary>Whether the host is currently installed.</summary>
        public static bool IsInstalled { get; private set; }

        /// <summary>
        /// Ensures the singleton host exists (creating a hidden <c>DontDestroyOnLoad</c> GameObject on first call).
        /// Safe to call repeatedly and from any of the init entry points. No-op outside play mode.
        /// </summary>
        public static void Install()
        {
            if (IsInstalled || !Application.isPlaying) return;
            var go = new GameObject("PFound.ContentDeliveryRuntime") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<ContentDeliveryRuntime>();
            IsInstalled = true;
        }

        /// <summary>Removes the host (used on teardown / tests).</summary>
        public static void Uninstall()
        {
            if (!IsInstalled) return;
            IsInstalled = false;
            var go = s_instance.gameObject;
            if (Application.isPlaying) Destroy(go); else DestroyImmediate(go);
        }

        // Without a reload of the domain, the session of the last play mode would still hear of it and write its note.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ForgetLastPlayMode() => Paused = _ => { };

        // Not Application.focusChanged: that is not enough on Android.
        private void OnApplicationPause(bool isPaused) => Paused(isPaused);

        private void OnEnable() => Application.lowMemory += OnLowMemory;
        private void OnDisable() => Application.lowMemory -= OnLowMemory;

        private void OnDestroy()
        {
            if (s_instance == this) IsInstalled = false;
        }

        private void Update()
        {
            // Only walks the queue when something is actually deferred (cheap guard inside AssetManager).
            if (AssetManager.DeferredUnloadFrames > 0) AssetManager.PumpDeferredUnloads(Time.frameCount);
        }

        private static void OnLowMemory() => AssetManager.HandleLowMemory();
    }
}
