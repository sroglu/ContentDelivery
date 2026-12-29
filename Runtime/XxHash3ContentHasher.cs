using System;
using System.IO;
using Unity.Collections;
using Unity.Mathematics;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// <see cref="IContentHasher"/> backed by <see cref="Unity.Collections.xxHash3"/> (Burst-SIMD). The default
    /// hasher for the engine layer: content integrity here is not a security boundary (a kids-app CDN), so a fast
    /// non-cryptographic 64-bit digest is the right trade — far cheaper than SHA-256 when verifying large bundles
    /// on-device. The build pipeline names bundles with this same hasher so producer and consumer agree.
    /// The digest is the two 32-bit halves of the 64-bit hash, lowercase hex (16 chars).
    /// </summary>
    public sealed class XxHash3ContentHasher : IContentHasher
    {
        private const int PieceSize = 1 << 16;

        public string Compute(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            return Hash(data);
        }

        /// <summary>The same hash as <see cref="Compute"/> of all its bytes, without having them in memory at once.</summary>
        public unsafe string ComputeFile(string path)
        {
            var state = new xxHash3.StreamingState(isHash64: true);
            var piece = new byte[PieceSize];
            using (var file = File.OpenRead(path))
            fixed (byte* p = piece)
                for (int count = file.Read(piece, 0, PieceSize); count > 0; count = file.Read(piece, 0, PieceSize))
                    state.Update(p, count);
            return ToHex(state.DigestHash64());
        }

        public bool Verify(byte[] data, string expectedHash) =>
            string.Equals(Compute(data), expectedHash, StringComparison.OrdinalIgnoreCase);

        private static unsafe string Hash(byte[] data)
        {
            // xxHash3 takes a pointer + length; pin the array (use a 1-byte scratch for the empty case so the
            // fixed pointer is valid — length 0 hashes nothing regardless).
            byte[] pinTarget = data.Length == 0 ? s_empty : data;
            fixed (byte* p = pinTarget) return ToHex(xxHash3.Hash64(p, data.Length));
        }

        private static string ToHex(uint2 hash) => hash.x.ToString("x8") + hash.y.ToString("x8");

        private static readonly byte[] s_empty = new byte[1];
    }
}
