using System.Runtime.CompilerServices;

// The tests stage a package into a folder of their own and validate single parts, without a build and without touching the
// StreamingAssets of the project.
[assembly: InternalsVisibleTo("PFound.ContentDelivery.Tests")]
