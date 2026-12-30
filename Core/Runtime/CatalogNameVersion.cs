using System;
using System.Globalization;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// The version stamped into a catalog file name: <c>catalog_&lt;gameId&gt;_v&lt;appVersion&gt;_b&lt;build&gt;[_&lt;mode&gt;][_&lt;hash&gt;].lzma</c>.
    /// The <see cref="AppVersion"/> (the player's <c>Application.version</c>) scopes a catalog to an app release; the
    /// monotonic <see cref="Build"/> counter orders catalogs within/across releases. Ordering is
    /// (appVersion, build) so a resolver can reject an OLDER catalog (rollback / stale pointer) — a downgrade guard.
    /// Content hashes stay purely content-derived (dedup); ordering lives here, in the name, not in the hash.
    /// </summary>
    public readonly struct CatalogNameVersion : IComparable<CatalogNameVersion>
    {
        public readonly string AppVersion;   // e.g. "1.0.0"
        public readonly int Build;           // monotonic build counter
        public readonly string Mode;         // dev/prod posture token, or null on names without it
        public readonly string Hash;         // hash of the bytes of the file, or null on names without it
        public readonly bool Parsed;         // false when the name carried no version postfix

        public CatalogNameVersion(string appVersion, int build, string mode = null, string hash = null)
        {
            AppVersion = appVersion ?? string.Empty;
            Build = build;
            Mode = string.IsNullOrEmpty(mode) ? null : mode;
            Hash = string.IsNullOrEmpty(hash) ? null : hash;
            Parsed = true;
        }

        public static readonly CatalogNameVersion None = default; // Parsed == false

        /// <summary>
        /// Builds the catalog file name — ONE binary <c>.lzma</c> file that carries ALL metadata in its name:
        /// <c>catalog_&lt;gameId&gt;_v&lt;appVersion&gt;_b&lt;build&gt;[_&lt;mode&gt;][_&lt;hash&gt;].lzma</c>.
        /// <paramref name="appVersion"/> underscores → '-' (delimiter-safe). <paramref name="mode"/> (e.g. "dev"/"prod")
        /// distinguishes dev &amp; prod builds; <paramref name="hash"/> is the hash of the bytes of this file (its identity) and
        /// goes LAST — same shape as bundles (<c>bundlepack_…_&lt;hash&gt;.lzma</c>). Both are optional (omit → no token):
        /// the config emits a hash-less name it can predict, the build stamps the real hash. An app compares it with what it
        /// has downloaded, and it only finds a hash behind a mode.
        /// </summary>
        public static string Compose(string gameId, string appVersion, int build, string mode = null, string hash = null)
        {
            string modeToken = string.IsNullOrEmpty(mode) ? string.Empty : $"_{mode}";
            string hashToken = string.IsNullOrEmpty(hash) ? string.Empty : $"_{hash}";
            return $"catalog_{gameId}_v{SpellAppVersion(appVersion)}_b{build}{modeToken}{hashToken}.lzma";
        }

        /// <summary>
        /// The version of an app as the names of files have it: in the name of a catalog an underscore divides the parts.
        /// </summary>
        public static string SpellAppVersion(string appVersion) =>
            string.IsNullOrEmpty(appVersion) ? "0" : appVersion.Replace('_', '-').Replace(' ', '-');

        /// <summary>
        /// Reads the version out of a catalog file name. It is the last <c>_v&lt;appVersion&gt;</c> with a
        /// <c>_b&lt;digits&gt;</c> right behind it: a gameId may hold underscores and look like a version, and a content hash
        /// may begin with a <c>b</c>. Returns <see cref="None"/> (Parsed == false) for an un-versioned legacy name.
        /// </summary>
        public static CatalogNameVersion Parse(string catalogFileName)
        {
            if (string.IsNullOrEmpty(catalogFileName)) return None;

            // Strip the extension (.lzma — the current single-file form; .json — legacy embedded catalogs).
            string name = catalogFileName;
            if (name.EndsWith(".lzma", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 5);
            else if (name.EndsWith(".json", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 5);

            string[] parts = name.Split('_');
            for (int i = parts.Length - 1; i > 0; i--)
            {
                string appVersion = After('v', parts[i - 1]), number = After('b', parts[i]);
                if (appVersion.Length == 0 || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int build)) continue;
                return new CatalogNameVersion(appVersion, build,
                    i + 1 < parts.Length ? parts[i + 1] : null, i + 2 < parts.Length ? parts[i + 2] : null);
            }
            return None;
        }

        private static string After(char letter, string part) =>
            part.Length > 0 && part[0] == letter ? part.Substring(1) : string.Empty;

        /// <summary>(appVersion, build) order. App version compared numeric-component-wise (1.10 &gt; 1.9), then build.</summary>
        public int CompareTo(CatalogNameVersion other)
        {
            int v = CompareAppVersions(AppVersion, other.AppVersion);
            return v != 0 ? v : Build.CompareTo(other.Build);
        }

        /// <summary>
        /// Whether this content was made before the other one. A name without a version in it is never older and never newer.
        /// </summary>
        public bool IsOlderThan(CatalogNameVersion other) => Parsed && other.Parsed && CompareTo(other) < 0;

        // Dotted numeric compare with ordinal fallback for any non-numeric segment.
        private static int CompareAppVersions(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.Ordinal)) return 0;
            string[] pa = (a ?? string.Empty).Split('.');
            string[] pb = (b ?? string.Empty).Split('.');
            int n = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < n; i++)
            {
                string sa = i < pa.Length ? pa[i] : "0";
                string sb = i < pb.Length ? pb[i] : "0";
                if (int.TryParse(sa, out int na) && int.TryParse(sb, out int nb))
                {
                    if (na != nb) return na.CompareTo(nb);
                }
                else
                {
                    int c = string.Compare(sa, sb, StringComparison.Ordinal);
                    if (c != 0) return c;
                }
            }
            return 0;
        }

        public override string ToString() =>
            Parsed ? $"v{AppVersion} b{Build}{(Mode != null ? " " + Mode : string.Empty)}" : "<unversioned>";
    }
}
