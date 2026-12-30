using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>The host of the content system is only there while a game plays, so this goes into play mode.</summary>
    public sealed class ContentDeliveryRuntimeTests
    {
        private static ContentDeliveryRuntime[] Hosts() =>
            Resources.FindObjectsOfTypeAll<ContentDeliveryRuntime>().Where(host => host.gameObject.scene.IsValid()).ToArray();

        [UnityTest]
        public IEnumerator TheHost_IsThereOnce_UntilItIsRemovedOrDestroyed()
        {
            ContentDeliveryRuntime.Install();
            Assert.IsFalse(ContentDeliveryRuntime.IsInstalled, "nothing plays");

            yield return new EnterPlayMode();
            ContentDeliveryRuntime.Install();
            ContentDeliveryRuntime.Install();
            Assert.IsTrue(ContentDeliveryRuntime.IsInstalled);
            Assert.AreEqual(1, Hosts().Length);

            ContentDeliveryRuntime.Uninstall();
            ContentDeliveryRuntime.Uninstall();
            Assert.IsFalse(ContentDeliveryRuntime.IsInstalled);
            ContentDeliveryRuntime.Install();
            yield return null; // the first one goes at the end of the frame
            Assert.IsTrue(ContentDeliveryRuntime.IsInstalled, "that says nothing about the second one");

            Object.Destroy(Hosts().Single().gameObject); // by somebody else
            yield return null;
            Assert.IsFalse(ContentDeliveryRuntime.IsInstalled);
            ContentDeliveryRuntime.Install();
            Assert.AreEqual(1, Hosts().Length, "it can come again");

            ContentDeliveryRuntime.Uninstall();
            yield return new ExitPlayMode();
        }
    }
}
