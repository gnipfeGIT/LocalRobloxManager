using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using LocalRobloxManager.Core;

namespace LocalRobloxManager;

public sealed class AccountRow(AccountRecord record) : INotifyPropertyChanged
{
    private bool _selected;
    private string _status = "Ready";
    private string _performanceText = "";
    public string PerformanceText { get => _performanceText; set { _performanceText = value; Changed(); } }
    private string _automationText = "";
    public string AutomationText { get => _automationText; set { _automationText = value; Changed(); } }
    public AccountRecord Record { get; private set; } = record;
    public long Id => Record.UserId;
    public string Title => string.IsNullOrWhiteSpace(Record.Alias) ? Record.DisplayName : Record.Alias;
    public string Handle => "@" + Record.Username;
    public string Group => Record.Group;
    public string Initials => string.Concat(Title.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(s => char.ToUpperInvariant(s[0])));
    public string SelectionLabel => "Select @" + Record.Username;
    public bool IsSelected { get => _selected; set { if (_selected != value) { _selected = value; Changed(); } } }
    public string Status { get => _status; set { _status = value; Changed(); Changed(nameof(StatusBrush)); } }
    public ClientIdentity? Identity { get; set; }
    public bool DemoRunning { get; set; }
    public bool IsRunning => Identity is not null || DemoRunning;
    public string MemoryText { get; private set; } = "—";
    public string MemoryDetail { get; private set; } = "";
    public string MemoryTooltip { get; private set; } = "Private working set is comparable to Task Manager's Memory column. Total working set is used by the RAM policy. Refresh times may differ.";
    public string UptimeText { get; private set; } = "—";
    public Brush StatusBrush => new SolidColorBrush(IsRunning ? Color.FromRgb(131, 224, 184) : Status.Contains("sign", StringComparison.OrdinalIgnoreCase) ? Color.FromRgb(243, 205, 128) : Color.FromRgb(156, 168, 185));
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    public void ReplaceRecord(AccountRecord value)
    {
        Record = value;
        foreach (var name in new[] { nameof(Title), nameof(Handle), nameof(Group), nameof(Initials), nameof(SelectionLabel) }) Changed(name);
    }
    public void SetMetrics(double memory, TimeSpan uptime)
        => SetMetrics(new MemoryMetrics(memory, memory, memory), uptime);
    public void SetMetrics(MemoryMetrics memory, TimeSpan uptime)
    {
        MemoryText = memory.PrivateWorkingSetMb is { } resident ? resident.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB" : "Unavailable";
        MemoryDetail = $"WS {memory.WorkingSetMb:0} MB";
        MemoryTooltip = $"PID {Identity?.ProcessId.ToString() ?? "demo"}\nPrivate working set: {memory.PrivateWorkingSetMb?.ToString("0.0") ?? "unavailable"} MB\nTotal working set: {memory.WorkingSetMb:0.0} MB (RAM policy uses this)\nPrivate committed memory: {memory.PrivateCommitMb:0.0} MB (not capped)\nCompare this PID in Task Manager. Its active-private counter and refresh timing can differ slightly.";
        UptimeText = uptime.TotalHours >= 1 ? $"{(int)uptime.TotalHours}h {uptime.Minutes:00}m" : $"{uptime.Minutes}m {uptime.Seconds:00}s";
        Changed(nameof(MemoryText)); Changed(nameof(MemoryDetail)); Changed(nameof(MemoryTooltip)); Changed(nameof(UptimeText)); Changed(nameof(StatusBrush));
    }
    public void ResetMetrics()
    {
        MemoryText = "—"; MemoryDetail = ""; MemoryTooltip = "No tracked client"; UptimeText = "—";
        Changed(nameof(MemoryText)); Changed(nameof(MemoryDetail)); Changed(nameof(MemoryTooltip)); Changed(nameof(UptimeText)); Changed(nameof(StatusBrush));
    }
}

public sealed record GroupItem(string? Group, string Name, int Count);
