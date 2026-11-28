using System.Text.Json;
using System.Text.Json.Serialization;

namespace GSM.Core.Tweaks;

/// <summary>One application of a tweak: what was there before, what the app wrote, when, and whether it worked.</summary>
public sealed class ChangeRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string TweakId { get; init; }
    public required string TweakName { get; init; }
    public TweakCategory Category { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public List<ValueChange> Changes { get; init; } = [];
    public bool Success { get; init; }
    public string? Error { get; init; }
    public DateTime? RevertedAt { get; set; }

    [JsonIgnore] public bool IsActive => Success && RevertedAt is null && Changes.Count > 0;
}

/// <summary>Persistent history of every change (%LOCALAPPDATA%\GamingSetupManager\changes.json), written atomically.</summary>
public sealed class ChangeJournal
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly object _gate = new();
    private readonly List<ChangeRecord> _records;

    public ChangeJournal(string? path = null)
    {
        _path = path ?? Path.Combine(AppPaths.DataDir, "changes.json");
        _records = File.Exists(_path) ? Deserialize(File.ReadAllText(_path)) : [];
    }

    public IReadOnlyList<ChangeRecord> Records { get { lock (_gate) return [.. _records]; } }

    public void Add(ChangeRecord r) { lock (_gate) { _records.Add(r); Save(); } }

    public void Save()
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_records, Json));
            File.Move(tmp, _path, overwrite: true); // never leave a half-written journal
        }
    }

    public void Export(string file) { lock (_gate) File.WriteAllText(file, JsonSerializer.Serialize(_records, Json)); }

    /// <summary>Merges records from a backup file; returns how many were new. Every target must be one the app knows how to restore.</summary>
    public int Import(string file, Func<string, bool> isValidTarget)
    {
        var incoming = Deserialize(File.ReadAllText(file));
        var bad = incoming.SelectMany(r => r.Changes).FirstOrDefault(c => !isValidTarget(c.Target));
        if (bad is not null) throw new InvalidDataException($"Backup contém alvo inválido: {bad.Target}");
        lock (_gate)
        {
            var known = _records.Select(r => r.Id).ToHashSet();
            var added = incoming.Where(r => known.Add(r.Id)).ToList();
            _records.AddRange(added);
            _records.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
            Save();
            return added.Count;
        }
    }

    private static List<ChangeRecord> Deserialize(string json) =>
        JsonSerializer.Deserialize<List<ChangeRecord>>(json, Json) ?? throw new InvalidDataException("Arquivo de histórico vazio.");
}
