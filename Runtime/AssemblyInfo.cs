using System.Runtime.CompilerServices;

// The play-mode parity suite drives AssetManager's static, ref-counted state and needs to reset it
// between tests; expose internals to the test assembly only.
[assembly: InternalsVisibleTo("PFound.ContentDelivery.Tests")]

// The editor reads a catalog and the package inside of the app with the code of the app, and the open project does not
// find what a bundle does not find either (AssertNoComponent).
[assembly: InternalsVisibleTo("PFound.ContentDelivery.Editor")]
