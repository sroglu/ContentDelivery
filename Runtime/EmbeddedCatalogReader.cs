using System;
using System.IO;
using System.Text;
using Cysharp.Threading.Tasks;
using UnityEngine;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Transport;

namespace PFound.ContentDelivery
{
    /// <summary>The result of reading the build-embedded catalog.</summary>
    public readonly struct EmbeddedCatalogResult
    {
        public readonly bool Found;
        public readonly Catalog Catalog;
        /// <summary>The embedded catalog's file name (from the pointer) — used to decide embedded-matches-required.</summary>
        public readonly string FileName;
        /// <summary>Which file could not be used, and why. Null when the catalog was found.</summary>
        public readonly string Problem;

        public EmbeddedCatalogResult(bool found, Catalog catalog, string fileName, string problem = null)
        {
            Found = found;
            Catalog = catalog;
            FileName = fileName;
            Problem = problem;
        }

        public static readonly EmbeddedCatalogResult NotFound = new EmbeddedCatalogResult(false, null, null);
    }

    /// <summary>
    /// Reads the catalog shipped inside the build. Two hops: the small pointer file
    /// (<see cref="AssetBundleLayout.EmbeddedCatalogPointerFileName"/> in
    /// <see cref="ContentPlatform.GetEmbeddedAssetBundlePath"/>) names the catalog
    /// file, then that catalog's bytes are read and decoded via <see cref="CatalogCodec"/> (PFound binary/JSON,
    /// optionally LZMA — see the catalog-format decision). Platform-safe: on platforms whose StreamingAssets is a
    /// jar/URL (Android) it fetches with <see cref="UnityWebRequestTransport"/>; elsewhere it uses <see cref="File"/>.
    /// Fail-soft — an absent, unreadable or damaged pointer/catalog is "not found" and a warning, never an exception, so
    /// a purely-remote app boots normally and a broken build still opens with what the server or the cache has.
    /// </summary>
    public static class EmbeddedCatalogReader
    {
        /// <summary>
        /// Reads the catalog of <paramref name="platformFolder"/>; null = the active platform. Every miss is logged with
        /// its path: without it, a wrong folder looks exactly like an app that ships no content.
        /// </summary>
        public static UniTask<EmbeddedCatalogResult> TryReadEmbeddedCatalogAsync(string platformFolder = null) =>
            TryReadAsync(ContentPlatform.GetEmbeddedAssetBundlePath(platformFolder));

        /// <summary>The same for an app that has its content in <paramref name="folder"/>.</summary>
        internal static async UniTask<EmbeddedCatalogResult> TryReadAsync(string folder)
        {
            var embedded = await ReadAsync(folder);
            if (!embedded.Found) Debug.LogWarning($"[ContentDelivery] No catalog inside of the app: {embedded.Problem}");
            return embedded;
        }

        /// <summary>Reads the catalog in <paramref name="folder"/> and leaves the log to the caller.</summary>
        internal static async UniTask<EmbeddedCatalogResult> ReadAsync(string folder)
        {
            string path = Combine(folder, AssetBundleLayout.EmbeddedCatalogPointerFileName);
            try
            {
                string catalogFileName = Encoding.UTF8.GetString(await ReadBytesAsync(path)).Trim();
                if (catalogFileName.Length == 0) return Miss("The file names no catalog");

                path = Combine(folder, catalogFileName);
                Catalog catalog = CatalogCodec.Decode(await ReadBytesAsync(path), CatalogJson.ParseUtf8);
                return new EmbeddedCatalogResult(true, catalog, catalogFileName);
            }
            catch (Exception e)
            {
                return Miss(e.Message);
            }

            EmbeddedCatalogResult Miss(string reason) => new EmbeddedCatalogResult(false, null, null, $"'{path}': {reason}");
        }

        private static string Combine(string dir, string file) =>
            AssetBundleLayout.IsUrl(dir) ? AssetBundleLayout.CombineUrl(dir, file) : Path.Combine(dir, file);

        // Both throw when the file cannot be read.
        private static async UniTask<byte[]> ReadBytesAsync(string path) =>
            AssetBundleLayout.IsUrl(path) ? await new UnityWebRequestTransport().DownloadBytesAsync(path) : File.ReadAllBytes(path);
    }
}
