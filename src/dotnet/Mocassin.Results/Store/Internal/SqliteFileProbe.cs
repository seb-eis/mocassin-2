// SPDX-License-Identifier: MIT

namespace Mocassin.Results.Store.Internal;

/// <summary>
/// Reads non-mutating SQLite file-header facts before a read-only connection is opened.
/// </summary>
internal static class SqliteFileProbe
{
    private static ReadOnlySpan<byte> Magic => "SQLite format 3\0"u8;

    /// <summary>
    /// Returns whether a SQLite database header declares WAL format versions (bytes 18/19 equal 2).
    /// Non-SQLite or unreadable files return false so the normal open path reports the format error.
    /// </summary>
    public static bool HasWalHeader(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Span<byte> header = stackalloc byte[100];
            var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            if (read < header.Length || !header[..16].SequenceEqual(Magic))
            {
                return false;
            }

            return header[18] == 2 || header[19] == 2;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}
