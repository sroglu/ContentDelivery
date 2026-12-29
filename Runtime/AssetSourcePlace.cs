namespace PFound.ContentDelivery
{
    /// <summary>
    /// Where a source stands in the line that <see cref="AssetManager"/> asks for an address, first to last. The place
    /// decides, not the time of the registration. Only between two sources of the same place the later one is asked first.
    /// </summary>
    public enum AssetSourcePlace
    {
        /// <summary>Before all others, the open project too. For tools and tests that swap single assets or slow them down.</summary>
        Override,

        /// <summary>The open project, while the fast path of the editor is on: what is worked on wins over what was built.</summary>
        Project,

        /// <summary>The content of the app, from its bundles. The place of every source that names none.</summary>
        Content,

        /// <summary>Asked when nobody else has the address.</summary>
        Fallback,
    }
}
