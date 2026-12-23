using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatPaper.Core.Models;

namespace MatPaper.Core.Files;

/// <summary>The description of a library in its own folder (<c>.thixpaper/library.json</c>): another computer that opens the folder knows it is the same library.</summary>
public sealed record LibraryManifest
{
    public Guid Id { get; init; }

    public string Name { get; init; } = "";

    public int FormatVersion { get; init; } = LibraryLayout.FormatVersion;

    public DateTimeOffset CreateDate { get; init; }

    /// <summary>The program that made it (<c>MatPaper 0.1.12-20261205</c>).</summary>
    public string CreatedBy { get; init; } = "";
}

/// <summary>The names of a library (<c>.thixpaper/catalog.json</c>): one list per kind, as people read it.</summary>
public sealed record LibraryCatalog
{
    public List<CatalogFileEntry> Correspondents { get; init; } = [];

    public List<CatalogFileEntry> DocumentTypes { get; init; } = [];

    public List<CatalogFileEntry> Tags { get; init; } = [];

    public List<CatalogFileEntry> Projects { get; init; } = [];

    /// <summary>
    /// For whom documents are; in a file of its own (<c>recipients.json</c>, <see cref="LibraryFiles.ReadRecipients"/>): an older program writes catalog.json whole
    /// and would drop what it does not know.
    /// </summary>
    [JsonIgnore]
    public List<CatalogFileEntry> Recipients { get; init; } = [];

    public List<CatalogFileEntry> ListOf(CatalogKind kind) => kind switch
    {
        CatalogKind.Correspondent => Correspondents,
        CatalogKind.DocumentType => DocumentTypes,
        CatalogKind.Tag => Tags,
        CatalogKind.Recipient => Recipients,
        _ => Projects,
    };
}

/// <summary>One name in <c>catalog.json</c>; the properties of MatPaper's names are only in memory (a MatPaper library), never in the file.</summary>
public sealed record CatalogFileEntry
{
    public string Name { get; init; } = "";

    public string? Color { get; init; }

    public string? Match { get; init; }

    public string? Notes { get; init; }

    /// <summary>MatPaper: the id of the entry.</summary>
    [JsonIgnore]
    public long? RemoteId { get; init; }

    [JsonIgnore]
    public string? Email { get; init; }

    [JsonIgnore]
    public string? Phone { get; init; }

    /// <summary>A recipient's address (<c>recipients.json</c>); MatPaper: a correspondent's too.</summary>
    [JsonIgnore]
    public string? Address { get; init; }

    /// <summary>Recipients: how else they are written.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> OtherNames { get; init; } = [];

    /// <summary>Recipients: a person, not a company.</summary>
    [JsonIgnore]
    public bool IsPerson { get; init; }

    /// <summary>Recipients: what the file says beyond that (a later program's fields), kept when it is written.</summary>
    [JsonIgnore]
    public Dictionary<string, JsonElement>? Further { get; init; }

    [JsonIgnore]
    public bool IsCommon { get; init; }

    [JsonIgnore]
    public string? Owner { get; init; }

    /// <summary>MatPaper: false for a project of somebody else.</summary>
    [JsonIgnore]
    public bool CanEdit { get; init; } = true;
}

/// <summary>Reads and writes the JSON files of a library (manifest, catalog, saved searches): indented and readable, written atomically.</summary>
public static class LibraryFiles
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static LibraryManifest? ReadManifest(string root) => ReadJson<LibraryManifest>(LibraryLayout.ManifestFile(root));

    public static void WriteManifest(string root, LibraryManifest manifest)
    {
        Directory.CreateDirectory(LibraryLayout.DataDirectory(root));
        WriteJson(LibraryLayout.ManifestFile(root), manifest);
        HideDataFolder(root);
    }

    /// <summary>The correspondents, types, tags and projects of the library (a missing or broken file: none).</summary>
    public static LibraryCatalog ReadCatalog(string root) => ReadJson<LibraryCatalog>(LibraryLayout.CatalogFile(root)) ?? new LibraryCatalog();

    public static void WriteCatalog(string root, LibraryCatalog catalog)
    {
        Directory.CreateDirectory(LibraryLayout.DataDirectory(root));
        WriteJson(LibraryLayout.CatalogFile(root), catalog);
    }

    /// <summary>For whom documents of the library are (a missing or broken file: none listed).</summary>
    public static List<CatalogFileEntry> ReadRecipients(string root) =>
        [.. (ReadJson<RecipientsFile>(LibraryLayout.RecipientsFile(root))?.Recipients ?? []).Where(entry => !string.IsNullOrWhiteSpace(entry.Name)).Select(entry => new CatalogFileEntry
        {
            Name = entry.Name.Trim(),
            IsPerson = entry.Kind == "person",
            OtherNames = [.. (entry.OtherNames ?? []).Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim())],
            Address = entry.Address,
            Notes = entry.Notes,
            Further = entry.Further,
        })];

    /// <summary>Writes the recipients when the file says something else; what another program put into it stays.</summary>
    public static void WriteRecipients(string root, IReadOnlyList<CatalogFileEntry> recipients)
    {
        var path = LibraryLayout.RecipientsFile(root);
        var before = ReadJson<RecipientsFile>(path);
        if (before is null && recipients.Count == 0)
        {
            return;
        }

        var file = (before ?? new RecipientsFile()) with
        {
            Recipients = [.. recipients.Select(entry => new RecipientEntry
            {
                Name = entry.Name,
                Kind = entry.IsPerson ? "person" : "company",
                OtherNames = entry.OtherNames.Count > 0 ? [.. entry.OtherNames] : null,
                Address = string.IsNullOrWhiteSpace(entry.Address) ? null : entry.Address,
                Notes = string.IsNullOrWhiteSpace(entry.Notes) ? null : entry.Notes,
                Further = entry.Further,
            })],
        };
        if (before is not null && ToJson(before) == ToJson(file))
        {
            return;
        }

        Directory.CreateDirectory(LibraryLayout.DataDirectory(root));
        WriteJson(path, file);
    }

    private sealed record RecipientsFile
    {
        public int Version { get; init; } = 1;

        public List<RecipientEntry> Recipients { get; init; } = [];

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Further { get; init; }
    }

    private sealed record RecipientEntry
    {
        public string Name { get; init; } = "";

        /// <summary><c>company</c> or <c>person</c>.</summary>
        public string? Kind { get; init; }

        public List<string>? OtherNames { get; init; }

        public string? Address { get; init; }

        public string? Notes { get; init; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Further { get; init; }
    }

    /// <summary>
    /// The number ranges of the archive numbers, the default one first; without the file (a library from before) the one range ASN. A file of its own, not part
    /// of catalog.json: an older program writes that one whole and would drop what it does not know.
    /// </summary>
    public static IReadOnlyList<NumberRange> ReadNumberRanges(string root)
    {
        var ranges = (ReadJson<NumberRangesFile>(LibraryLayout.NumberRangesFile(root))?.Ranges ?? [])
            .Where(range => NumberRange.IsValidPrefix(range.Prefix))
            .DistinctBy(range => range.Prefix, StringComparer.OrdinalIgnoreCase)
            .Select(range => new NumberRange(range.Prefix, range.Name ?? "", range.Digits is >= 1 and <= NumberRange.MaxDigits ? range.Digits : NumberRange.DefaultDigits))
            .ToList();
        return ranges.Count > 0 ? ranges : NumberRange.Standard;
    }

    public static void WriteNumberRanges(string root, IEnumerable<NumberRange> ranges)
    {
        Directory.CreateDirectory(LibraryLayout.DataDirectory(root));
        WriteJson(LibraryLayout.NumberRangesFile(root), new NumberRangesFile
        {
            Ranges = [.. ranges.Select(range => new NumberRangeEntry { Prefix = range.Prefix, Name = range.Name, Digits = range.Digits })],
        });
    }

    private sealed record NumberRangesFile
    {
        public int Version { get; init; } = 1;

        public List<NumberRangeEntry> Ranges { get; init; } = [];
    }

    private sealed record NumberRangeEntry
    {
        public string Prefix { get; init; } = "";

        public string? Name { get; init; }

        public int Digits { get; init; } = NumberRange.DefaultDigits;
    }

    /// <summary>The blocked contents of the library (a missing or broken file: none).</summary>
    public static List<BlockedEntry> ReadBlocklist(string root) => ReadJson<BlocklistFile>(LibraryLayout.BlocklistFile(root))?.Blocked ?? [];

    public static void WriteBlocklist(string root, IEnumerable<BlockedEntry> entries)
    {
        Directory.CreateDirectory(LibraryLayout.DataDirectory(root));
        WriteJson(LibraryLayout.BlocklistFile(root), new BlocklistFile { Blocked = [.. entries.OrderBy(entry => entry.BlockedDate)] });
    }

    private sealed record BlocklistFile
    {
        public int Version { get; init; } = 1;

        public List<BlockedEntry> Blocked { get; init; } = [];
    }

    /// <summary>Every saved search of the library (a broken file is left out).</summary>
    public static IReadOnlyList<SavedSearch> ReadSearches(string root)
    {
        var directory = LibraryLayout.SearchesDirectory(root);
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return [.. Directory.EnumerateFiles(directory, "*.json")
            .Select(ReadJson<SavedSearch>)
            .OfType<SavedSearch>()
            .OrderBy(search => search.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static void WriteSearch(string root, SavedSearch search)
    {
        Directory.CreateDirectory(LibraryLayout.SearchesDirectory(root));
        WriteJson(SearchFile(root, search.Id), search);
    }

    public static void DeleteSearch(string root, Guid id)
    {
        var path = SearchFile(root, id);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public static string SearchFile(string root, Guid id) => Path.Combine(LibraryLayout.SearchesDirectory(root), id.ToString("N") + ".json");

    public static T? ReadJson<T>(string path)
        where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void WriteJson<T>(string path, T value)
    {
        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, Options) + "\n", new UTF8Encoding(false));
        File.Move(temporary, path, overwrite: true);
    }

    public static string ToJson<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T? FromJson<T>(string json)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The data folder is hidden on Windows too (a dot hides it on macOS and on the NAS).</summary>
    private static void HideDataFolder(string root)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var info = new DirectoryInfo(LibraryLayout.DataDirectory(root));
            info.Attributes |= FileAttributes.Hidden;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // only cosmetic
        }
    }
}
