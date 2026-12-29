using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Tests
{
    public sealed class DeviceDiskSpaceTests
    {
        // The Mac is asked with the same call as an iPad. So a wrong place in its answer is found here.
        [Test]
        public void SaysWhatDotNetSaysOnAComputer_AlsoForAFolderThatIsNotThereYet()
        {
            foreach (string folder in new[] { Application.temporaryCachePath, Path.Combine(Application.temporaryCachePath, "not", "there", "yet") })
            {
                Assert.IsTrue(new DriveDiskSpace().TryGetFree(Application.temporaryCachePath, out long expected));
                Assert.IsTrue(new DeviceDiskSpace().TryGetFree(folder, out long free), folder);
                Assert.Less(Math.Abs(free - expected), 1L << 30, $"{free} and {expected}: other programs write too, but not so much");
            }
        }

        [Test]
        public void WithoutAnAnswer_ItSaysSo()
        {
            Assert.IsFalse(new DeviceDiskSpace().TryGetFree(string.Empty, out long free));
            Assert.AreEqual(0, free);
        }
    }
}
