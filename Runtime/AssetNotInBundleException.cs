using System;
using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// The catalog says in which bundle an asset is, and the bundle does not give it. Unity says nothing about that. It is a
    /// mistake in the content or in the code that asks, so a second download would bring the same.
    /// </summary>
    internal sealed class AssetNotInBundleException : ContentDeliveryException
    {
        /// <param name="part">What was wanted of a <c>main[part]</c>; null = <paramref name="main"/> itself.</param>
        public AssetNotInBundleException(AssetBundle bundle, string bundleName, string main, string part, Type type)
            : base($"The bundle '{bundleName}' has " + (
                !bundle.Contains(main) ? $"no '{main}', as {type.Name} or as anything else." :
                part == null ? $"'{main}', but not as {type.Name}." :
                $"'{main}', but no {type.Name} '{part}' in it.")) { }
    }
}
