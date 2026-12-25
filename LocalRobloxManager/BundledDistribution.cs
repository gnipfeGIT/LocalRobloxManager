using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using LocalRobloxManager.Core;

namespace LocalRobloxManager;

internal static class BundledDistribution
{
    internal const string ArchiveSha256 = "4ADB003C7E1BC0663ED12178A9B3828D215F3F516B1189B6BBEF33F03105B7E9";
    private const string ArchiveName = "LocalRobloxManager.BES.zip";
    private static readonly object Gate = new();
    private static string? _besPath;
    private static Assembly Assembly => typeof(BundledDistribution).Assembly;
    internal static bool IsBundled => Assembly.GetManifestResourceNames().Contains(ArchiveName);
    internal static string ExpectedBesPath => IsBundled
        ? Path.Combine(App.DataDirectory, "Tools", "BES-1.7.10-" + ArchiveSha256[..12], "BES.exe")
        : Path.Combine(AppContext.BaseDirectory, "Tools", "BES", "BES.exe");
    internal static string BesPath
    {
        get
        {
            if (!IsBundled) return ExpectedBesPath;
            lock (Gate)
            {
                if (_besPath is not null && File.Exists(_besPath)) return _besPath;
                using var source = Assembly.GetManifestResourceStream(ArchiveName) ?? throw new UserMessageException("The bundled BES archive is unavailable.");
                using var bytes = new MemoryStream(); source.CopyTo(bytes);
                if (Convert.ToHexString(SHA256.HashData(bytes.GetBuffer().AsSpan(0, checked((int)bytes.Length)))) != ArchiveSha256)
                    throw new UserMessageException("The included BES archive failed its integrity check. Download a fresh copy of the manager.");
                bytes.Position = 0;
                string root = Path.GetDirectoryName(ExpectedBesPath)!;
                ExtractArchive(bytes, root);
                _besPath = Path.Combine(root, "BES.exe");
                return _besPath;
            }
        }
    }
    internal static void ExportDocumentation()
    {
        const string prefix = "LocalRobloxManager.Docs.";
        foreach (string resource in Assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal)))
        {
            string relative = resource[prefix.Length..];
            if (relative.StartsWith("ThirdPartyNotices.", StringComparison.Ordinal)) relative = Path.Combine("ThirdPartyNotices", relative["ThirdPartyNotices.".Length..]);
            using var stream = Assembly.GetManifestResourceStream(resource)!; using var bytes = new MemoryStream(); stream.CopyTo(bytes);
            AtomicFiles.Write(Path.Combine(App.DataDirectory, "Documentation", relative), bytes.ToArray());
        }
    }
    internal static void ExtractArchive(Stream stream, string root)
    {
        root = Path.GetFullPath(root);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count > 256) throw new UserMessageException("The bundled tool archive is unexpectedly large.");
        var files = new List<(ZipArchiveEntry Entry, string Path)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); long total = 0;
        // Validate the entire archive before writing anything.
        foreach (var entry in archive.Entries)
        {
            string name = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            if (name.Length == 0 || name.Any(char.IsControl) || name.Contains(':') || Path.IsPathRooted(name)) throw new UserMessageException("The bundled tool archive contains an invalid path.");
            string path = Path.GetFullPath(Path.Combine(root, name));
            if (!path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !seen.Add(path))
                throw new UserMessageException("The bundled tool archive contains a conflicting or unsafe path.");
            if (entry.Name.Length == 0) continue;
            if (entry.Length > 8 * 1024 * 1024 || (total += entry.Length) > 64 * 1024 * 1024) throw new UserMessageException("The bundled tool archive exceeds its size limit.");
            files.Add((entry, path));
        }
        Directory.CreateDirectory(root);
        foreach (var (entry, path) in files)
        {
            RejectReparse(root);
            string parent = Path.GetDirectoryName(path)!;
            var parents = new Stack<string>();
            while (!parent.Equals(root, StringComparison.OrdinalIgnoreCase)) { parents.Push(parent); parent = Path.GetDirectoryName(parent)!; }
            while (parents.TryPop(out var directory)) { Directory.CreateDirectory(directory); RejectReparse(directory); }
            if (File.Exists(path)) RejectReparse(path);
            using var input = entry.Open(); byte[] content = new byte[checked((int)entry.Length)]; input.ReadExactly(content);
            if (File.Exists(path))
            {
                using var current = File.OpenRead(path);
                if (SHA256.HashData(current).AsSpan().SequenceEqual(SHA256.HashData(content))) continue;
            }
            AtomicFiles.Write(path, content);
        }
    }
    private static void RejectReparse(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new UserMessageException("The bundled tool folder contains a redirected path. Choose your own BES.exe or restore the manager's tool folder.");
    }
}
