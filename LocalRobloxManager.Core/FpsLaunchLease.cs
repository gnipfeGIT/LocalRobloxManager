using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace LocalRobloxManager.Core;

public sealed partial class RobloxFpsSettings
{
    private string PendingPath => Path.Combine(Path.GetDirectoryName(_backup)!, "fps-launch-pending.json");
    private sealed record PendingLaunch(byte[] Original, byte[] Staged);

    // Best-effort native launch setting, not a live per-process FPS limiter.
    public FpsLaunchLease StageLaunch(int fps)
    {
        PerformancePreferences.ValidateFps(fps);
        RecoverPendingLaunch();
        var (document, before) = Read();
        byte[] original = before ?? Serialize(document);
        var field = GetField(document);
        if (field is null) Properties(document).Add(new XElement("int", new XAttribute("name", "FramerateCap"), fps));
        else field.Value = fps.ToString(System.Globalization.CultureInfo.InvariantCulture);
        byte[] staged = Serialize(document);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var stream = new FileStream(FilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        try
        {
            using var current = new MemoryStream(); stream.CopyTo(current);
            if (!current.ToArray().AsSpan().SequenceEqual(before ?? []))
                throw new UserMessageException("Roblox settings changed before launch. Try again; no existing settings were overwritten.");
            // Write-ahead recovery journal. Readers can read; writers cannot replace the staged value during startup.
            AtomicFiles.Write(PendingPath, JsonSerializer.SerializeToUtf8Bytes(new PendingLaunch(original, staged), AccountVault.JsonOptions));
            stream.Position = 0; stream.Write(staged); stream.SetLength(staged.Length); stream.Flush(true);
            return new FpsLaunchLease(stream, original, PendingPath);
        }
        catch { stream.Dispose(); throw; }
    }

    public void RecoverPendingLaunch()
    {
        if (!File.Exists(PendingPath)) return;
        if (new FileInfo(PendingPath).Length > 6 * 1024 * 1024)
            throw new UserMessageException("The FPS launch recovery file is invalid. No Roblox settings were changed.");
        PendingLaunch pending;
        try { pending = JsonSerializer.Deserialize<PendingLaunch>(File.ReadAllText(PendingPath), AccountVault.JsonOptions) ?? throw new InvalidDataException(); }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        { throw new UserMessageException("The FPS launch recovery file could not be read. No Roblox settings were changed."); }
        if (pending.Original is null || pending.Staged is null) throw new UserMessageException("Invalid FPS recovery data.");
        if (!File.Exists(FilePath)) throw new UserMessageException("Roblox settings were removed after an interrupted launch. FPS recovery was left for manual review.");
        byte[] current = File.ReadAllBytes(FilePath);
        if (current.AsSpan().SequenceEqual(pending.Original)) { File.Delete(PendingPath); return; }
        if (!current.AsSpan().SequenceEqual(pending.Staged))
            throw new UserMessageException("Roblox settings changed after an interrupted FPS launch. Recovery did not overwrite them. Review Backups/FPS/fps-launch-pending.json in the manager data folder.");
        AtomicFiles.Write(FilePath, pending.Original);
        File.Delete(PendingPath);
    }

    private static byte[] Serialize(XDocument document)
    {
        using var buffer = new MemoryStream();
        using (var writer = XmlWriter.Create(buffer, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, CloseOutput = false })) document.Save(writer);
        return buffer.ToArray();
    }
}

public sealed class FpsLaunchLease : IDisposable
{
    private readonly FileStream _stream;
    private readonly byte[] _original;
    private readonly string _pending;
    private bool _ended;
    internal FpsLaunchLease(FileStream stream, byte[] original, string pending)
    { _stream = stream; _original = original; _pending = pending; }
    public void Dispose()
    {
        if (_ended) return;
        try
        {
            _stream.Position = 0; _stream.Write(_original); _stream.SetLength(_original.Length); _stream.Flush(true);
            File.Delete(_pending);
        }
        finally { _ended = true; _stream.Dispose(); }
    }
}
