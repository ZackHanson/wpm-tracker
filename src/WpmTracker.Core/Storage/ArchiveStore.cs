using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WpmTracker.Core.Models;

namespace WpmTracker.Core.Storage;

/// <summary>
/// Crash-safe, append-only JSONL archive for typing bursts plus settings persistence and CSV export.
/// </summary>
public sealed class ArchiveStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _fileLock = new();

    public string ArchiveDirectory { get; }
    public string BurstsFilePath { get; }
    public string SettingsFilePath { get; }

    public ArchiveStore(string? archiveDirectory = null)
    {
        ArchiveDirectory = string.IsNullOrWhiteSpace(archiveDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpmTracker")
            : archiveDirectory;

        Directory.CreateDirectory(ArchiveDirectory);
        BurstsFilePath = Path.Combine(ArchiveDirectory, "typing_archive.jsonl");
        SettingsFilePath = Path.Combine(ArchiveDirectory, "settings.json");
    }

    public List<TypingBurst> LoadAllBursts()
    {
        lock (_fileLock)
        {
            var results = new List<TypingBurst>();
            if (!File.Exists(BurstsFilePath))
            {
                return results;
            }

            foreach (var line in File.ReadLines(BurstsFilePath, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    var burst = JsonSerializer.Deserialize<TypingBurst>(line, JsonOptions);
                    if (burst is not null)
                    {
                        results.Add(burst);
                    }
                }
                catch (JsonException)
                {
                    // Skip any corrupted partial line safely.
                }
            }

            results.Sort((a, b) => a.EndUtc.CompareTo(b.EndUtc));
            return results;
        }
    }

    public void AppendBurst(TypingBurst burst)
    {
        lock (_fileLock)
        {
            Directory.CreateDirectory(ArchiveDirectory);
            var json = JsonSerializer.Serialize(burst, JsonOptions);
            using var stream = new FileStream(BurstsFilePath, FileMode.Append, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            writer.WriteLine(json);
            writer.Flush();
        }
    }

    public bool DeleteBurst(Guid id)
    {
        lock (_fileLock)
        {
            if (!File.Exists(BurstsFilePath))
            {
                return false;
            }

            var bursts = LoadAllBursts();
            var removed = bursts.RemoveAll(b => b.Id == id) > 0;
            if (!removed)
            {
                return false;
            }

            RewriteAllLocked(bursts);
            return true;
        }
    }

    public void ClearArchive()
    {
        lock (_fileLock)
        {
            if (File.Exists(BurstsFilePath))
            {
                File.Delete(BurstsFilePath);
            }
        }
    }

    public void ExportCsv(string destinationPath, IEnumerable<TypingBurst> bursts)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id,StartLocal,EndLocal,StartUtc,EndUtc,Wpm,RawWpm,WordCount,DurationSeconds,CharacterCount,EffectiveCharacterCount,BackspaceCount,EndReason");

        foreach (var b in bursts.OrderBy(x => x.EndUtc))
        {
            sb.Append(b.Id).Append(',')
              .Append(b.StartUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append(',')
              .Append(b.EndUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append(',')
              .Append(b.StartUtc.ToString("O", CultureInfo.InvariantCulture)).Append(',')
              .Append(b.EndUtc.ToString("O", CultureInfo.InvariantCulture)).Append(',')
              .Append(b.Wpm.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
              .Append(b.RawWpm.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
              .Append(b.WordCount.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(b.DurationSeconds.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
              .Append(b.CharacterCount.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(b.EffectiveCharacterCount.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(b.BackspaceCount.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(b.EndReason).AppendLine();
        }

        File.WriteAllText(destinationPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public TrackerSettings LoadSettings()
    {
        lock (_fileLock)
        {
            if (!File.Exists(SettingsFilePath))
            {
                return new TrackerSettings();
            }

            try
            {
                var json = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
                var loaded = JsonSerializer.Deserialize<TrackerSettings>(json, PrettyJsonOptions);
                return (loaded ?? new TrackerSettings()).Clone();
            }
            catch
            {
                return new TrackerSettings();
            }
        }
    }

    public void SaveSettings(TrackerSettings settings)
    {
        lock (_fileLock)
        {
            Directory.CreateDirectory(ArchiveDirectory);
            var json = JsonSerializer.Serialize(settings.Clone(), PrettyJsonOptions);
            var tempPath = SettingsFilePath + ".tmp";
            File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, SettingsFilePath, overwrite: true);
        }
    }

    private void RewriteAllLocked(List<TypingBurst> bursts)
    {
        var tempPath = BurstsFilePath + ".tmp";
        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
        {
            foreach (var burst in bursts)
            {
                writer.WriteLine(JsonSerializer.Serialize(burst, JsonOptions));
            }
            writer.Flush();
        }

        File.Move(tempPath, BurstsFilePath, overwrite: true);
    }
}
