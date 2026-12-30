using System;
using System.Collections;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;
using static PFound.ContentDelivery.Tests.TestTools;
using Object = UnityEngine.Object;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>The host of the content system is only there while a game plays, so this goes into play mode.</summary>
    public sealed class ContentDeliveryRuntimeTests
    {
        private static ContentDeliveryRuntime[] Hosts() =>
            Resources.FindObjectsOfTypeAll<ContentDeliveryRuntime>().Where(host => host.gameObject.scene.IsValid()).ToArray();

        [UnityTearDown]
        public IEnumerator End()
        {
            ContentDeliveryRuntime.Uninstall();
            ForgetTheApp();
            if (Application.isPlaying) yield return new ExitPlayMode();
        }

        private static async UniTask StartAnApp()
        {
            string file = NewPlace("catalog");
            File.WriteAllBytes(file, CatalogBinary.Write(new Catalog(new[] { new CatalogBundle { Name = "a", Hash = "b" } }, Array.Empty<CatalogAsset>())));
            await ContentDeliveryBootstrap.InitializeAsync(remoteBaseUrl: "", new Uri(file).AbsoluteUri);
            File.Delete(file);
        }

        [UnityTest]
        public IEnumerator TheHost_ComesWithTheStartOfAnApp_AndIsThereOnce_UntilItIsRemovedOrDestroyed()
        {
            ContentDeliveryRuntime.Install();
            Assert.IsFalse(ContentDeliveryRuntime.IsInstalled, "nothing plays");

            yield return new EnterPlayMode();
            yield return StartAnApp().ToCoroutine();
            Assert.IsTrue(ContentDeliveryRuntime.IsInstalled);
            ContentDeliveryRuntime.Install();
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
        }
    }
}
