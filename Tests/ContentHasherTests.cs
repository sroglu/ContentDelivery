using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// The xxHash3 content hasher (engine default): a content address must be deterministic, self-consistent
    /// between byte and file forms, and verify correctly — those are the only properties content-addressing
    /// relies on (it is integrity, not security, so the digest need not be cryptographic).
    /// </summary>
    public sealed class ContentHasherTests
    {
        private readonly IContentHasher _hasher = new XxHash3ContentHasher();

        [Test]
        public void Hash_IsDeterministic_AndDistinguishesContent()
        {
            var a = Encoding.UTF8.GetBytes("bundle-bytes-A");
            var b = Encoding.UTF8.GetBytes("bundle-bytes-B");

            Assert.AreEqual(_hasher.Compute(a), _hasher.Compute(a), "same bytes must hash identically");
            Assert.AreNotEqual(_hasher.Compute(a), _hasher.Compute(b), "different bytes must hash differently");
            Assert.AreEqual(16, _hasher.Compute(a).Length, "64-bit digest is 16 lowercase hex chars");
        }

        [Test]
        public void Verify_MatchesComputed_AndRejectsWrong()
        {
            var data = Encoding.UTF8.GetBytes("verify-me");
            string hash = _hasher.Compute(data);
            Assert.IsTrue(_hasher.Verify(data, hash));
            Assert.IsFalse(_hasher.Verify(data, _hasher.Compute(Encoding.UTF8.GetBytes("other"))));
        }

        // A file is read in pieces of 64 KB, and the hash itself changes its way at 240 bytes and works in blocks of 1024.
        [Test]
        public void ComputeFile_EqualsComputeBytes_ForEverySize()
        {
            const int piece = 1 << 16;
            string path = Path.Combine(Application.temporaryCachePath, "pf_cd_hash_" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (int size in new[]
                {
                    0, 1, 16, 17, 128, 129, 240, 241, 255, 256, 257, 319, 320, 321, 1023, 1024, 1025, 1088, 5000,
                    piece - 1, piece, piece + 1, piece + 63, piece + 64, piece + 65, piece + 256, piece + 257, 2 * piece, 2 * piece + 1, 3000001,
                })
                {
                    var data = new byte[size];
                    new System.Random(size).NextBytes(data);
                    File.WriteAllBytes(path, data);
                    Assert.AreEqual(_hasher.Compute(data), _hasher.ComputeFile(path), size + " bytes");
                }
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void EmptyInput_HashesWithoutThrowing()
        {
            Assert.AreEqual(16, _hasher.Compute(Array.Empty<byte>()).Length);
        }
    }
}
