using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PD.Designer.App;

internal interface ISettingDefinition
{
    string Id { get; }
}

internal enum SettingApplyMode { Live, OnCommit, Restart }

internal sealed record SettingDefinition<T>(string Id, string Category, string Label, string Description,
    T Default, Func<T, bool> IsValid, SettingApplyMode ApplyMode = SettingApplyMode.OnCommit,
    JsonSerializerOptions? Codec = null) : ISettingDefinition;

// The local baseline is what this instance presented, not what another instance last wrote.
// Writes merge only local edits into fresh disk contents under a cross-process lock.
internal sealed class SettingsStore
{
    private static readonly JsonDocumentOptions ReadOptions = new() { MaxDepth = 32 };
    private static readonly JsonSerializerOptions WriteOptions = new() { MaxDepth = 32, WriteIndented = true };
    private readonly string _path;
    private readonly string _format;
    private readonly int _maximumBytes;
    private JsonObject _data = new();
    private JsonObject _pending = new();
    private readonly JsonObject _seed = new();
    private readonly HashSet<string> _removed = new(StringComparer.Ordinal);
    private string? _observedHash;
    private int _loadedVersion = 1;
    private bool _readOnly;

    internal SettingsStore(string path, string format = "ProjectPD.DesignerSettings", int maximumBytes = 1024 * 1024)
    {
        _path = Path.GetFullPath(path);
        _format = format;
        _maximumBytes = maximumBytes;
        try
        {
            var file = Read(_path);
            if (file is not null) { Use(file.Value); }
        }
        catch (JsonException)
        {
            try
            {
                using var gate = Lock();
                try
                {
                    var file = Read(_path);
                    if (file is not null) { Use(file.Value); }
                }
                catch (JsonException)
                {
                    string corrupt = Path.Combine(Path.GetDirectoryName(_path)!,
                        $"{Path.GetFileNameWithoutExtension(_path)}.corrupt-{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}.json");
                    File.Move(_path, corrupt);
                    try
                    {
                        var backup = Read(_path + ".bak");
                        if (backup is { } good)
                        {
                            Use(good);
                            _observedHash = Write(_path, good.Root);
                        }
                    }
                    catch (Exception error) when (IsReadFailure(error)) { }
                    Diagnostics.Add($"Recovered {Path.GetFileName(_path)} after invalid JSON. Original saved as {Path.GetFileName(corrupt)}.");
                }
            }
            catch (Exception error) when (IsReadFailure(error)) { Block(error.Message); }
        }
        catch (Exception error) when (IsReadFailure(error)) { Block(error.Message); }
    }

    internal List<string> Diagnostics { get; } = [];
    internal event Action<ISettingDefinition>? Changed;
    internal bool HasData { get; private set; }
    internal bool ReadOnly => _readOnly;

    internal T Get<T>(SettingDefinition<T> definition)
    {
        if (!TryGet(definition.Id, out var raw)) { return definition.Default; }
        try
        {
            var value = raw.Deserialize<T>(definition.Codec);
            if (definition.IsValid(value!)) { return value!; }
        }
        catch (Exception error) when (error is JsonException or ArgumentException or FormatException or InvalidOperationException) { }
        string message = $"Invalid Designer setting: {definition.Id}.";
        if (!Diagnostics.Contains(message)) { Diagnostics.Add(message); }
        return definition.Default;
    }

    internal void Set<T>(SettingDefinition<T> definition, T value)
    {
        if (!definition.IsValid(value)) { throw new ArgumentException($"Invalid Designer setting: {definition.Id}."); }
        if (Put(definition.Id, JsonSerializer.SerializeToNode(value, definition.Codec))) { Changed?.Invoke(definition); }
    }

    internal bool TryGet(string id, out JsonNode? value)
    {
        value = null;
        return !_removed.Contains(id) && (_pending.TryGetPropertyValue(id, out value) ||
            _data.TryGetPropertyValue(id, out value));
    }

    internal bool Put(string id, JsonNode? value)
    {
        if (TryGet(id, out var before) && Equal(before, value)) { return false; }
        _removed.Remove(id);
        _pending[id] = value?.DeepClone();
        return true;
    }

    internal void Remove(string id)
    {
        _pending.Remove(id);
        _removed.Add(id);
    }

    internal JsonObject Entries() => Merge(_data, _pending, _removed);
    internal void Seed(string id, JsonNode? value) => _seed[id] = value?.DeepClone();

    internal JsonObject ReadImport(string path) => Read(path) is { } file && file.Version == 1
        ? (JsonObject)file.Entries.DeepClone() : throw new FormatException($"Choose a version 1 {_format} file.");

    internal void Export(string path, JsonObject? entries = null)
    {
        if (string.Equals(Path.GetFullPath(path), _path, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("Choose a destination outside the active settings file.");
        }
        Write(Path.GetFullPath(path), new JsonObject { ["format"] = _format, ["version"] = entries is null ? _loadedVersion : 1, ["entries"] = entries ?? Entries() });
    }

    internal void Save()
    {
        if (_pending.Count == 0 && _seed.Count == 0 && _removed.Count == 0 || _readOnly) { return; }
        using var gate = Lock();
        var disk = Read(_path);
        if (disk is { Version: > 1 }) { Block("The file belongs to a newer version of PD Designer."); return; }
        var basis = disk is { } file ? file.Hash == _observedHash ? _data : file.Entries :
            _observedHash is null ? _data : new JsonObject();
        if (disk is null && _seed.Count > 0) { basis = Merge(basis, _seed); }
        if (_pending.Count == 0 && _removed.Count == 0 && disk is not null)
        {
            Use(disk.Value);
            _seed.Clear();
            return;
        }
        var merged = Merge(basis, _pending, _removed);
        var envelope = disk is { } existing ? (JsonObject)existing.Root.DeepClone() : new JsonObject();
        envelope["format"] = _format;
        envelope["version"] = 1;
        envelope["entries"] = merged;
        _observedHash = Write(_path, envelope);
        _data = merged;
        _pending = new();
        _seed.Clear();
        _removed.Clear();
        HasData = true;
    }

    private void Use((JsonObject Root, JsonObject Entries, int Version, string Hash) file)
    {
        _data = file.Entries;
        _observedHash = file.Hash;
        _loadedVersion = file.Version;
        HasData = true;
        if (file.Version > 1) { Block("The file belongs to a newer version of PD Designer."); }
    }

    private void Block(string reason)
    {
        _readOnly = true;
        Diagnostics.Add($"{Path.GetFileName(_path)} is read-only for this session. {reason}");
    }

    private FileStream Lock()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        for (int attempt = 0; ; attempt++)
        {
            try { return new(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 15) { Thread.Sleep(15); }
        }
    }

    private (JsonObject Root, JsonObject Entries, int Version, string Hash)? Read(string path)
    {
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length > _maximumBytes) { throw new FormatException("The file exceeds its size limit."); }
            byte[] bytes = new byte[checked((int)input.Length)];
            input.ReadExactly(bytes);
            if (JsonNode.Parse(bytes, documentOptions: ReadOptions) is not JsonObject root ||
                root["format"] is not JsonValue format || !format.TryGetValue<string>(out var name) || name != _format ||
                root["version"] is not JsonValue version || !version.TryGetValue<int>(out int number) || number < 1 ||
                root["entries"] is not JsonObject entries)
            {
                throw new FormatException("The settings format or version is invalid.");
            }
            return (root, entries, number, Hash(bytes));
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private string Write(string path, JsonObject data)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(data, WriteOptions);
        if (bytes.Length > _maximumBytes) { throw new IOException("The settings exceed their size limit."); }
        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) { File.Replace(temp, path, path + ".bak"); }
            else { File.Move(temp, path); }
            return Hash(bytes);
        }
        finally { if (File.Exists(temp)) { File.Delete(temp); } }
    }

    private static JsonObject Merge(JsonObject basis, JsonObject changes, IEnumerable<string>? removed = null)
    {
        var result = (JsonObject)basis.DeepClone();
        foreach (var (key, value) in changes) { result[key] = value?.DeepClone(); }
        if (removed is not null) { foreach (string key in removed) { result.Remove(key); } }
        return result;
    }

    internal static bool Equal(JsonNode? first, JsonNode? second) =>
        first is null ? second is null : second is not null && first.ToJsonString() == second.ToJsonString();

    internal static bool IsReadFailure(Exception error) => error is IOException or UnauthorizedAccessException or
        JsonException or FormatException or ArgumentException or InvalidOperationException;
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
