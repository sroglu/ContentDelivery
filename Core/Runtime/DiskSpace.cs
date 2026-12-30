using System;
using System.IO;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// Says how much room a device has for new files. Every system is asked in another way, so the engine layer has one of its
    /// own, and a test one that is full.
    /// </summary>
    public interface IDiskSpace
    {
        /// <param name="folder">Where the files shall go; it does not have to be there yet.</param>
        /// <returns>False when the device does not say it. Then nothing is refused beforehand.</returns>
        bool TryGetFree(string folder, out long bytes);
    }

    /// <summary>Asks .NET. That works on a computer. On a tablet Unity's .NET has no answer.</summary>
    public sealed class DriveDiskSpace : IDiskSpace
    {
        public bool TryGetFree(string folder, out long bytes)
        {
            try
            {
                // The folder and not its root: another disk can be mounted anywhere below the root.
                bytes = new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace;
                return true;
            }
            catch (Exception)
            {
                bytes = 0;
                return false;
            }
        }
    }

    /// <summary>
    /// How .NET says that a disk has become full while a file was written: an <see cref="IOException"/> with one of two
    /// numbers of Windows. Unity uses them on every system.
    /// </summary>
    public static class DiskFull
    {
        private const int OfDisk = unchecked((int)0x80070070);
        private const int OfOpenFile = unchecked((int)0x80070027);

        public static bool IsReasonFor(Exception e) => e is IOException && (e.HResult == OfDisk || e.HResult == OfOpenFile);

        /// <summary>For a transport whose library says it in another way.</summary>
        public static IOException Error(string message) => new IOException(message + " (the disk is full)", OfDisk);
    }

    /// <summary>What .NET throws when a file cannot be read, written or deleted, for whatever reason.</summary>
    internal static class FileError
    {
        public static bool Is(Exception e) => e is IOException || e is UnauthorizedAccessException;
    }
}
