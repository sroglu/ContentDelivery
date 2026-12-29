using System;
using System.IO;
using PFound.ContentDelivery.Core;
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX || UNITY_IOS || UNITY_TVOS || UNITY_VISIONOS
using System.Runtime.InteropServices;
#endif

namespace PFound.ContentDelivery
{
    /// <summary>
    /// Asks the system of the device how much room there is for the files of the app. .NET only answers on a computer
    /// (<see cref="DriveDiskSpace"/>). Main-thread only: Android does not answer any other one.
    /// </summary>
    public sealed class DeviceDiskSpace : IDiskSpace
    {
        public bool TryGetFree(string folder, out long bytes)
        {
            bytes = 0;
            try
            {
                // A system only knows folders that are there.
                string existing = Path.GetFullPath(folder);
                while (existing != null && !Directory.Exists(existing)) existing = Path.GetDirectoryName(existing);
                return existing != null && TryAsk(existing, out bytes);
            }
            catch (Exception)
            {
                return false; // it does not say it, so nothing is refused
            }
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static bool TryAsk(string folder, out long bytes)
        {
            using (var disk = new UnityEngine.AndroidJavaObject("android.os.StatFs", folder))
                bytes = disk.Call<long>("getAvailableBytes");
            return true;
        }
#elif UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX || UNITY_IOS || UNITY_TVOS || UNITY_VISIONOS
        // The Mac is asked in the same way as the iPad, so that the tests in the editor also cover the iPad.
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
        private const string Library = "libc";
#else
        private const string Library = "__Internal";
#endif

        private static bool TryAsk(string folder, out long bytes)
        {
            bool isAnswer = statvfs(folder, out StatVfs disk) == 0;
            bytes = disk.AvailableBlocks * (long)disk.BlockSize;
            return isAnswer;
        }

        [DllImport(Library, EntryPoint = "statvfs")]
        private static extern int statvfs(string folder, out StatVfs disk);

        // struct statvfs of <sys/statvfs.h>. The size of its blocks is f_frsize, f_bsize is a good size for writing.
        [StructLayout(LayoutKind.Sequential)]
        private struct StatVfs
        {
            private readonly UIntPtr _writeSize;
            private readonly UIntPtr _blockSize;
            private readonly uint _blocks, _freeBlocks, _availableBlocks, _files, _freeFiles, _availableFiles;
            private readonly UIntPtr _id, _flags, _longestName;

            public uint AvailableBlocks => _availableBlocks; // without the ones that only the system may use
            public ulong BlockSize => _blockSize.ToUInt64();
        }
#else
        private static bool TryAsk(string folder, out long bytes) => new DriveDiskSpace().TryGetFree(folder, out bytes);
#endif
    }
}
