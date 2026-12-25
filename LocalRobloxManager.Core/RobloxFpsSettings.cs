using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace LocalRobloxManager.Core;

public sealed record FpsBackup(bool FileExisted, string? OriginalValue);

// Only changes UserGameSettings.FramerateCap. Never writes ClientAppSettings/FastFlags.
public sealed partial class RobloxFpsSettings(string settingsPath, string backupDirectory)
{
    public string FilePath { get; } = Path.GetFullPath(settingsPath);
    private readonly string _backup = Path.Combine(Path.GetFullPath(backupDirectory), "fps-original.json");
    private readonly string _snapshot = Path.Combine(Path.GetFullPath(backupDirectory), "GlobalBasicSettings-before-FPS.xml");
    public bool CanRestore => File.Exists(_backup);

    public int? ReadCap()
    {
        if (!File.Exists(FilePath)) return null;
        var (document, _) = Read();
        return int.TryParse(GetField(document)?.Value, out int value) ? value : null;
    }

    public void SetCap(int fps)
    {
        PerformancePreferences.ValidateFps(fps);
        var (document, before) = Read();
        var properties = Properties(document);
        var field = GetField(document);
        if (!File.Exists(_backup))
        {
            if (before is not null) AtomicFiles.Write(_snapshot, before);
            AtomicFiles.Write(_backup, JsonSerializer.SerializeToUtf8Bytes(new FpsBackup(before is not null, field?.Value), AccountVault.JsonOptions));
        }
        if (field is null) properties.Add(new XElement("int", new XAttribute("name", "FramerateCap"), fps));
        else field.Value = fps.ToString(System.Globalization.CultureInfo.InvariantCulture);
        SaveChecked(document, before);
    }

    public void Restore()
    {
        if (!CanRestore) throw new UserMessageException("There is no original FPS setting to restore yet.");
        FpsBackup original;
        try
        {
            original = JsonSerializer.Deserialize<FpsBackup>(File.ReadAllText(_backup), AccountVault.JsonOptions) ?? throw new InvalidDataException();
            if (original.OriginalValue is { } value && (value.Length > 32 || !int.TryParse(value, out _))) throw new InvalidDataException();
        }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        { throw new UserMessageException("The FPS backup could not be read. Roblox settings were left unchanged."); }
        var (document, before) = Read();
        var field = GetField(document);
        if (original.OriginalValue is null) field?.Remove();
        else if (field is null) Properties(document).Add(new XElement("int", new XAttribute("name", "FramerateCap"), original.OriginalValue));
        else field.Value = original.OriginalValue;
        SaveChecked(document, before);
    }

    private (XDocument Document, byte[]? Before) Read()
    {
        if (!File.Exists(FilePath))
            return (new XDocument(new XDeclaration("1.0", "utf-8", null),
                new XElement("roblox", new XAttribute("version", "4"), new XElement("External", "null"), new XElement("External", "nil"),
                    new XElement("Item", new XAttribute("class", "UserGameSettings"), new XAttribute("referent", "RBX0"), new XElement("Properties")))), null);
        try
        {
            if (new FileInfo(FilePath).Length > 2 * 1024 * 1024) throw new InvalidDataException();
            byte[] before = File.ReadAllBytes(FilePath);
            using var stream = new MemoryStream(before);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2 * 1024 * 1024 });
            var document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            if (document.Root?.Name != "roblox" || document.Root.Attribute("version")?.Value != "4") throw new InvalidDataException();
            Properties(document); GetField(document);
            return (document, before);
        }
        catch (Exception error) when (error is XmlException or InvalidDataException)
        { throw new UserMessageException("Roblox's settings XML is invalid or unfamiliar. It was not overwritten."); }
    }

    private static XElement Properties(XDocument document)
    {
        var items = document.Root!.Elements("Item").Where(x => (string?)x.Attribute("class") == "UserGameSettings").ToArray();
        if (items.Length != 1) throw new InvalidDataException();
        var properties = items[0].Elements("Properties").ToArray();
        if (properties.Length != 1) throw new InvalidDataException();
        return properties[0];
    }
    private static XElement? GetField(XDocument document)
    {
        var fields = Properties(document).Elements().Where(x => (string?)x.Attribute("name") == "FramerateCap").ToArray();
        if (fields.Length > 1 || fields.Length == 1 && fields[0].Name != "int") throw new InvalidDataException();
        return fields.SingleOrDefault();
    }
    private void SaveChecked(XDocument document, byte[]? before)
    {
        using var buffer = new MemoryStream();
        using (var writer = XmlWriter.Create(buffer, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, CloseOutput = false })) document.Save(writer);
        if (before is null ? File.Exists(FilePath) : !File.Exists(FilePath) || !File.ReadAllBytes(FilePath).AsSpan().SequenceEqual(before))
            throw new UserMessageException("Roblox settings changed while being edited. Close Roblox and try again; no settings were overwritten.");
        AtomicFiles.Write(FilePath, buffer.ToArray());
    }
}
