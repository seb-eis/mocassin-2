// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Mocassin.Results.Store.Internal;

/// <summary>
/// File operations used by collection/publication; injectable for deterministic failure tests.
/// </summary>
internal interface IResultsFileSystem
{
    public bool FileExists(string path);

    public void EnsureDirectory(string directory);

    public void WriteAllBytes(string path, byte[] bytes);

    public void Delete(string path);

    public void Move(string source, string destination, bool overwrite);

    public void FlushFile(string path);

    public void FlushDirectory(string directory);
}

/// <summary>
/// Default OS file system implementation with Unix directory fsync.
/// </summary>
internal sealed class ResultsFileSystem : IResultsFileSystem
{
    public static ResultsFileSystem Default { get; } = new();

    public bool FileExists(string path) => File.Exists(path);

    public void EnsureDirectory(string directory) => Directory.CreateDirectory(directory);

    public void WriteAllBytes(string path, byte[] bytes) => File.WriteAllBytes(path, bytes);

    public void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public void Move(string source, string destination, bool overwrite) =>
        File.Move(source, destination, overwrite);

    public void FlushFile(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.Read,
            bufferSize: 1,
            FileOptions.None);
        stream.Flush(flushToDisk: true);
    }

    public void FlushDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        UnixDirectorySync.Flush(directory);
    }
}

internal static class UnixDirectorySync
{
    [DllImport("libc", EntryPoint = "open", SetLastError = true, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
    private static extern int Fsync(int fileDescriptor);

    [DllImport("libc", EntryPoint = "close", SetLastError = true)]
    private static extern int Close(int fileDescriptor);

    public static void Flush(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var descriptor = Open(directory, 0);
        if (descriptor < 0)
        {
            throw Error("open", directory);
        }

        try
        {
            if (Fsync(descriptor) != 0)
            {
                throw Error("fsync", directory);
            }
        }
        finally
        {
            _ = Close(descriptor);
        }
    }

    private static IOException Error(string operation, string directory) =>
        new(
            $"Could not {operation} the results directory '{directory}'.",
            new Win32Exception(Marshal.GetLastPInvokeError()));
}
