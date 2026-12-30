using System.Collections;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;
using static PFound.ContentDelivery.Tests.TestTools;

namespace PFound.ContentDelivery.Tests
{
    public sealed class FileTroubleTests
    {
        // Each run has a folder of its own, because a file is told once as long as the app runs.
        [UnityTest]
        public IEnumerator WhatCannotBeDeleted_IsOneWarning_WithThePathAndTheReason() => UniTask.ToCoroutine(async () =>
        {
            string folder = NewPlace("trouble"), path = Path.Combine(folder, "pack");
            Directory.CreateDirectory(folder);
            File.WriteAllText(path + ".tmp", "half");
            File.SetAttributes(folder, FileAttributes.ReadOnly); // takes the right to delete in it
            using var log = new HeardInTheLog();
            try
            {
                for (int time = 1; time <= 2; time++)
                    Assert.IsInstanceOf<NetworkException>(await ErrorOf(TransportFile.WriteAsync(path, _ => throw new NetworkException("no answer")).AsUniTask()));
            }
            finally
            {
                File.SetAttributes(folder, FileAttributes.Normal);
                Directory.Delete(folder, true);
            }

            StringAssert.StartsWith($"[ContentDelivery] '{path}.tmp' cannot be deleted: Access to the path", log.Texts.Single());
            Assert.AreEqual(LogType.Warning, log.Types.Single());
        });
    }
}
