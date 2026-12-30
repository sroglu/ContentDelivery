using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery
{
    /// <summary>Writes the trouble with files that the core has met into the log of Unity.</summary>
    internal static class FileTroubleLog
    {
        // Before anything of the app runs. The editor also builds and tests without playing.
#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Connect() => FileTrouble.TellTo(text => Debug.LogWarning("[ContentDelivery] " + text));
    }
}
