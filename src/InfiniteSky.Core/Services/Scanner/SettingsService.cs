using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Scanner;

/// <summary>
/// Persists application settings in SQLite, seeds default v1 providers (PRD FR-8.3),
/// and supports cross-device JSON export/import with optional AES-GCM/PBKDF2 encrypted API keys (PRD FR-9.4).
/// </summary>
public class SettingsService : ISettingsService
{
    private const string SettingsRecordKey = "default";
    private const int ExportSchemaVersion = 2;
    private const int Pbkdf2Iterations = 600_000;
    private const int MinDecryptIterations = 100_000;
    private const int MaxDecryptIterations = 2_000_000;
    private const int MinExportPassphraseLength = 8;
    private const int MaxImportJsonChars = 1_048_576;
    private const int MaxImportedDestinations = 200;
    private const int MaxImportedRules = 500;
    private const int MaxCiphertextBytes = 65_536;
    private const string ExpectedAlgorithm = "AES-256-GCM";
    private const string ExpectedKdf = "PBKDF2-SHA256";
    private const int SaltSizeBytes = 16;
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private const int KeySizeBytes = 32;

    private static readonly HashSet<string> AllowedApiKeyProviderIds = CreateDefaultProviders()
        .Where(p => p.RequiresApiKey && !string.IsNullOrWhiteSpace(p.Id))
        .Select(p => p.Id)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions StorageJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly JsonSerializerOptions ExportJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly LibraryDatabase _database;
    private readonly ISecureKeyStore? _secureKeyStore;
    private volatile string? _cachedSettingsJson;

    public SettingsService(LibraryDatabase database, ISecureKeyStore? secureKeyStore = null)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _secureKeyStore = secureKeyStore;
    }

    public async Task<AppSettings> LoadAsync(CancellationToken ct = default)
    {
        var cachedJson = _cachedSettingsJson;
        if (!string.IsNullOrWhiteSpace(cachedJson))
        {
            try
            {
                var cached = JsonSerializer.Deserialize<AppSettings>(cachedJson, StorageJsonOptions);
                if (cached != null)
                {
                    NormalizeAndSeedDefaults(cached);
                    return cached;
                }
            }
            catch (JsonException)
            {
                _cachedSettingsJson = null;
            }
        }

        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var record = await conn.FindAsync<AppSettingsRecord>(SettingsRecordKey).ConfigureAwait(false);

        AppSettings? settings = null;
        if (record != null && !string.IsNullOrWhiteSpace(record.SettingsJson))
        {
            try
            {
                settings = JsonSerializer.Deserialize<AppSettings>(record.SettingsJson, StorageJsonOptions);
            }
            catch (JsonException)
            {
                settings = null;
            }
        }

        var isNew = settings == null;
        settings ??= new AppSettings();

        NormalizeAndSeedDefaults(settings);

        if (isNew)
        {
            await SaveAsync(settings, ct).ConfigureAwait(false);
        }
        else
        {
            _cachedSettingsJson = JsonSerializer.Serialize(settings, StorageJsonOptions);
        }

        return settings;
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken ct = default)
    {
        if (settings == null)
            throw new ArgumentNullException(nameof(settings));

        NormalizeAndSeedDefaults(settings);

        var conn = await _database.GetConnectionAsync(ct).ConfigureAwait(false);
        var json = JsonSerializer.Serialize(settings, StorageJsonOptions);

        var record = new AppSettingsRecord
        {
            Key = SettingsRecordKey,
            SettingsJson = json,
            UpdatedAtUtc = DateTime.UtcNow
        };

        await conn.InsertOrReplaceAsync(record).ConfigureAwait(false);
        _cachedSettingsJson = json;
    }

    public async Task<string> ExportSettingsJsonAsync(
        bool includeApiKeys = false,
        string? passphrase = null,
        CancellationToken ct = default)
    {
        var settings = await LoadAsync(ct).ConfigureAwait(false);

        EncryptedApiKeysPayload? encryptedKeys = null;
        if (includeApiKeys)
        {
            if (string.IsNullOrWhiteSpace(passphrase))
            {
                throw new ArgumentException(
                    "A non-empty passphrase is required when exporting API keys.",
                    nameof(passphrase));
            }

            if (passphrase.Length < MinExportPassphraseLength)
            {
                throw new ArgumentException(
                    $"Passphrase must be at least {MinExportPassphraseLength} characters when exporting API keys.",
                    nameof(passphrase));
            }

            var keysToExport = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (_secureKeyStore != null)
            {
                foreach (var provider in settings.Providers.Where(p => p.RequiresApiKey && AllowedApiKeyProviderIds.Contains(p.Id)))
                {
                    ct.ThrowIfCancellationRequested();
                    var key = await _secureKeyStore.GetKeyAsync(provider.Id).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        keysToExport[provider.Id] = key;
                    }
                }
            }

            encryptedKeys = await Task.Run(() => EncryptApiKeys(keysToExport, passphrase, ExportSchemaVersion), ct)
                .ConfigureAwait(false);
        }

        var envelope = new SettingsExportEnvelope
        {
            SchemaVersion = ExportSchemaVersion,
            ExportedAtUtc = DateTime.UtcNow,
            ThemePreference = settings.ThemePreference,
            TagSeparator = settings.TagSeparator,
            InvalidCharStrategy = settings.InvalidCharStrategy,
            LastSortOrder = settings.LastSortOrder,
            MusicBrainzContactEmail = settings.MusicBrainzContactEmail,
            DestinationFolders = settings.DestinationFolders
                .OrderBy(d => d.SortOrder)
                .Select(d => new ExportedDestinationFolder
                {
                    Label = d.Label,
                    SortOrder = d.SortOrder
                })
                .ToList(),
            SmartFolderRules = settings.SmartFolderRules
                .Select(r => new SmartFolderRule
                {
                    Id = r.Id,
                    Field = r.Field,
                    ContainsValue = r.ContainsValue,
                    DestinationLabel = r.DestinationLabel,
                    IsEnabled = r.IsEnabled
                })
                .ToList(),
            Providers = settings.Providers
                .Select(p => new ExportedProviderPreference
                {
                    Id = p.Id,
                    IsEnabled = p.IsEnabled,
                    Priority = p.Priority
                })
                .ToList(),
            EncryptedApiKeys = encryptedKeys
        };

        return JsonSerializer.Serialize(envelope, ExportJsonOptions);
    }

    public async Task<AppSettings> ImportSettingsJsonAsync(
        string json,
        string? passphrase = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(json))
            throw new ArgumentException("Settings JSON must not be empty.", nameof(json));

        if (json.Length > MaxImportJsonChars)
            throw new FormatException("Settings export JSON exceeds maximum allowed size (1 MB).");

        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("Settings JSON must not be empty.", nameof(json));

        SettingsExportEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<SettingsExportEnvelope>(json, ExportJsonOptions);
        }
        catch (JsonException ex)
        {
            throw new FormatException("Invalid settings export JSON format.", ex);
        }

        if (envelope == null)
            throw new FormatException("Settings export JSON could not be deserialized.");

        // Decrypt API keys before modifying local settings so a wrong passphrase aborts cleanly.
        Dictionary<string, string>? decryptedKeys = null;
        if (envelope.EncryptedApiKeys != null)
        {
            if (string.IsNullOrWhiteSpace(passphrase))
            {
                throw new ArgumentException(
                    "This settings file contains encrypted API keys. Provide the passphrase to import it.",
                    nameof(passphrase));
            }

            decryptedKeys = await Task.Run(
                () => DecryptApiKeys(envelope.EncryptedApiKeys, passphrase, envelope.SchemaVersion),
                ct).ConfigureAwait(false);
        }

        var current = await LoadAsync(ct).ConfigureAwait(false);

        // Apply portable preferences while preserving per-device SourceFolders and OnboardingCompleted.
        if (envelope.ThemePreference.HasValue)
        {
            current.ThemePreference = envelope.ThemePreference.Value;
        }
        current.TagSeparator = NormalizeTagSeparator(envelope.TagSeparator);
        current.InvalidCharStrategy = envelope.InvalidCharStrategy;
        current.LastSortOrder = envelope.LastSortOrder;
        current.MusicBrainzContactEmail = envelope.MusicBrainzContactEmail ?? string.Empty;

        // Merge destination folder labels, preserving existing per-device LocalPath mappings where labels match.
        var existingByLabel = new Dictionary<string, DestinationFolderConfig>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in current.DestinationFolders)
        {
            var label = existing.Label?.Trim();
            if (!string.IsNullOrWhiteSpace(label))
            {
                existingByLabel.TryAdd(label, existing);
            }
        }

        if (envelope.DestinationFolders != null)
        {
            var mergedDestinations = new List<DestinationFolderConfig>();
            var seenLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var imported in envelope.DestinationFolders.OrderBy(d => d.SortOrder).Take(MaxImportedDestinations))
            {
                var label = imported.Label?.Trim();
                if (string.IsNullOrWhiteSpace(label) || !seenLabels.Add(label))
                    continue;

                if (existingByLabel.TryGetValue(label, out var existing))
                {
                    existing.SortOrder = imported.SortOrder;
                    mergedDestinations.Add(existing);
                }
                else
                {
                    mergedDestinations.Add(new DestinationFolderConfig
                    {
                        Label = label,
                        LocalPath = string.Empty,
                        SortOrder = imported.SortOrder,
                        CanWrite = false
                    });
                }
            }

            current.DestinationFolders = mergedDestinations;
        }

        if (envelope.SmartFolderRules != null)
        {
            current.SmartFolderRules = envelope.SmartFolderRules
                .Take(MaxImportedRules)
                .Select(r => new SmartFolderRule
                {
                    Id = string.IsNullOrWhiteSpace(r.Id) ? Guid.NewGuid().ToString("N") : r.Id,
                    Field = r.Field,
                    ContainsValue = r.ContainsValue ?? string.Empty,
                    DestinationLabel = r.DestinationLabel ?? string.Empty,
                    IsEnabled = r.IsEnabled
                })
                .ToList();
        }

        NormalizeAndSeedDefaults(current);

        if (envelope.Providers != null)
        {
            var importedById = envelope.Providers
                .Where(p => !string.IsNullOrWhiteSpace(p.Id))
                .ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);

            foreach (var provider in current.Providers)
            {
                if (importedById.TryGetValue(provider.Id, out var pref))
                {
                    provider.IsEnabled = pref.IsEnabled;
                    provider.Priority = pref.Priority;
                }
            }
        }

        if (decryptedKeys != null && _secureKeyStore != null)
        {
            foreach (var kvp in decryptedKeys)
            {
                ct.ThrowIfCancellationRequested();
                if (!string.IsNullOrWhiteSpace(kvp.Key) &&
                    AllowedApiKeyProviderIds.Contains(kvp.Key) &&
                    !string.IsNullOrWhiteSpace(kvp.Value))
                {
                    await _secureKeyStore.SetKeyAsync(kvp.Key, kvp.Value).ConfigureAwait(false);
                }
            }
        }

        await SaveAsync(current, ct).ConfigureAwait(false);
        return current;
    }

    public static List<ProviderConfig> CreateDefaultProviders()
    {
        return new List<ProviderConfig>
        {
            new()
            {
                Id = "acoustid",
                DisplayName = "AcoustID",
                Category = ProviderCategory.Fingerprinting,
                TierDescription = "Free key",
                UsedForDescription = "Audio fingerprint lookup",
                GetKeyUrl = "https://acoustid.org/new-application",
                Notes = "Free application API key required for audio fingerprinting. Without a key, lookup falls back to existing tags.",
                RequiresApiKey = true,
                UsesContactEmail = false,
                IsEnabled = true,
                Priority = 1,
                Status = ProviderConnectionStatus.KeyRequiredNotSet
            },
            new()
            {
                Id = "musicbrainz",
                DisplayName = "MusicBrainz",
                Category = ProviderCategory.Metadata,
                TierDescription = "Free, no key",
                UsedForDescription = "Core metadata, MBID/ISRC",
                GetKeyUrl = "https://musicbrainz.org/",
                Notes = "No API key required. Provide a contact email for the User-Agent header (1 request/sec limit).",
                RequiresApiKey = false,
                UsesContactEmail = true,
                IsEnabled = true,
                Priority = 1,
                Status = ProviderConnectionStatus.NoKeyNeeded
            },
            new()
            {
                Id = "lrclib",
                DisplayName = "LRCLIB",
                Category = ProviderCategory.Lyrics,
                TierDescription = "Free, no key",
                UsedForDescription = "Synced & regular lyrics",
                GetKeyUrl = "https://lrclib.net/",
                Notes = "Free community database for time-synced (LRC) and regular lyrics.",
                RequiresApiKey = false,
                UsesContactEmail = false,
                IsEnabled = true,
                Priority = 1,
                Status = ProviderConnectionStatus.NoKeyNeeded
            },
            new()
            {
                Id = "musixmatch",
                DisplayName = "Musixmatch",
                Category = ProviderCategory.Lyrics,
                TierDescription = "Free + paid tiers",
                UsedForDescription = "Lyrics & writer credits",
                GetKeyUrl = "https://developer.musixmatch.com/",
                Notes = "Free tier returns partial lyrics (labeled 'Partial lyrics' and ranked last). Paid tier returns full & synced lyrics.",
                RequiresApiKey = true,
                UsesContactEmail = false,
                IsEnabled = true,
                Priority = 2,
                Status = ProviderConnectionStatus.KeyRequiredNotSet
            },
            new()
            {
                Id = "coverartarchive",
                DisplayName = "Cover Art Archive",
                Category = ProviderCategory.AlbumArt,
                TierDescription = "Free, no key",
                UsedForDescription = "Album art",
                GetKeyUrl = "https://coverartarchive.org/",
                Notes = "High-resolution album art linked to MusicBrainz releases.",
                RequiresApiKey = false,
                UsesContactEmail = false,
                IsEnabled = true,
                Priority = 1,
                Status = ProviderConnectionStatus.NoKeyNeeded
            },
            new()
            {
                Id = "deezer",
                DisplayName = "Deezer API",
                Category = ProviderCategory.AlbumArt,
                TierDescription = "Free, no key",
                UsedForDescription = "Album art, metadata",
                GetKeyUrl = "https://developers.deezer.com/",
                Notes = "Zero-auth high-resolution album artwork and metadata.",
                RequiresApiKey = false,
                UsesContactEmail = false,
                IsEnabled = true,
                Priority = 2,
                Status = ProviderConnectionStatus.NoKeyNeeded
            },
            new()
            {
                Id = "itunes",
                DisplayName = "iTunes Search API",
                Category = ProviderCategory.AlbumArt,
                TierDescription = "Free, no key",
                UsedForDescription = "Album art, metadata",
                GetKeyUrl = "https://developer.apple.com/library/archive/documentation/AudioVideo/Conceptual/iTuneSearchAPI/",
                Notes = "Zero-auth high-resolution album artwork and metadata.",
                RequiresApiKey = false,
                UsesContactEmail = false,
                IsEnabled = true,
                Priority = 3,
                Status = ProviderConnectionStatus.NoKeyNeeded
            },
            new()
            {
                Id = "discogs",
                DisplayName = "Discogs",
                Category = ProviderCategory.Metadata,
                TierDescription = "Free key",
                UsedForDescription = "Metadata, album art",
                GetKeyUrl = "https://www.discogs.com/settings/developers",
                Notes = "Free personal access token for release metadata and album art.",
                RequiresApiKey = true,
                UsesContactEmail = false,
                IsEnabled = false,
                Priority = 2,
                Status = ProviderConnectionStatus.KeyRequiredNotSet
            },
            new()
            {
                Id = "lastfm",
                DisplayName = "Last.fm",
                Category = ProviderCategory.Metadata,
                TierDescription = "Free key",
                UsedForDescription = "Genre tags, album art",
                GetKeyUrl = "https://www.last.fm/api/account/create",
                Notes = "Free API key for genre tags and album art.",
                RequiresApiKey = true,
                UsesContactEmail = false,
                IsEnabled = false,
                Priority = 3,
                Status = ProviderConnectionStatus.KeyRequiredNotSet
            }
        };
    }

    private static void NormalizeAndSeedDefaults(AppSettings settings)
    {
        settings.TagSeparator = NormalizeTagSeparator(settings.TagSeparator);
        settings.MusicBrainzContactEmail ??= string.Empty;
        settings.SourceFolders ??= new List<SourceFolderConfig>();
        settings.DestinationFolders ??= new List<DestinationFolderConfig>();
        settings.SmartFolderRules ??= new List<SmartFolderRule>();
        settings.Providers ??= new List<ProviderConfig>();
        settings.RecentSearches ??= new List<string>();
        settings.RecentSearches = settings.RecentSearches
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToList();

        var defaults = CreateDefaultProviders();
        if (settings.Providers.Count == 0)
        {
            settings.Providers = defaults;
            return;
        }

        var existingIds = new HashSet<string>(
            settings.Providers.Select(p => p.Id),
            StringComparer.OrdinalIgnoreCase);

        foreach (var def in defaults)
        {
            if (!existingIds.Contains(def.Id))
            {
                settings.Providers.Add(def);
            }
        }
    }

    private static string NormalizeTagSeparator(string? separator)
    {
        return separator is "/" or "," or ";" ? separator : "/";
    }

    private static byte[] BuildAssociatedData(int schemaVersion, string algorithm, string kdf, int iterations)
        => Encoding.UTF8.GetBytes($"v{schemaVersion}|{algorithm}|{kdf}|{iterations}");

    private static EncryptedApiKeysPayload EncryptApiKeys(
        Dictionary<string, string> keys,
        string passphrase,
        int schemaVersion)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        var derivedKey = Rfc2898DeriveBytes.Pbkdf2(
            passphrase,
            salt,
            Pbkdf2Iterations,
            HashAlgorithmName.SHA256,
            KeySizeBytes);

        var plaintext = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(keys, StorageJsonOptions));
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSizeBytes];
        var aad = BuildAssociatedData(schemaVersion, ExpectedAlgorithm, ExpectedKdf, Pbkdf2Iterations);

        try
        {
            using var aesGcm = new AesGcm(derivedKey, TagSizeBytes);
            aesGcm.Encrypt(nonce, plaintext, ciphertext, tag, aad);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(derivedKey);
            CryptographicOperations.ZeroMemory(plaintext);
        }

        return new EncryptedApiKeysPayload
        {
            Algorithm = ExpectedAlgorithm,
            Kdf = ExpectedKdf,
            Iterations = Pbkdf2Iterations,
            SaltBase64 = Convert.ToBase64String(salt),
            NonceBase64 = Convert.ToBase64String(nonce),
            TagBase64 = Convert.ToBase64String(tag),
            CiphertextBase64 = Convert.ToBase64String(ciphertext)
        };
    }

    private static Dictionary<string, string> DecryptApiKeys(
        EncryptedApiKeysPayload payload,
        string passphrase,
        int schemaVersion)
    {
        if (!string.Equals(payload.Algorithm, ExpectedAlgorithm, StringComparison.Ordinal))
            throw new CryptographicException("Unsupported encryption algorithm in settings export.");

        if (!string.Equals(payload.Kdf, ExpectedKdf, StringComparison.Ordinal))
            throw new CryptographicException("Unsupported key derivation function in settings export.");

        if (payload.Iterations < MinDecryptIterations || payload.Iterations > MaxDecryptIterations)
            throw new CryptographicException("Invalid PBKDF2 iteration count in encrypted API keys payload.");

        byte[] salt;
        byte[] nonce;
        byte[] tag;
        byte[] ciphertext;
        try
        {
            salt = Convert.FromBase64String(payload.SaltBase64);
            nonce = Convert.FromBase64String(payload.NonceBase64);
            tag = Convert.FromBase64String(payload.TagBase64);
            ciphertext = Convert.FromBase64String(payload.CiphertextBase64);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("Corrupted encrypted API keys payload.", ex);
        }

        if (salt.Length != SaltSizeBytes ||
            nonce.Length != NonceSizeBytes ||
            tag.Length != TagSizeBytes ||
            ciphertext.Length > MaxCiphertextBytes)
            throw new CryptographicException("Invalid cryptographic parameters in encrypted API keys payload.");

        var derivedKey = Rfc2898DeriveBytes.Pbkdf2(
            passphrase,
            salt,
            payload.Iterations,
            HashAlgorithmName.SHA256,
            KeySizeBytes);

        var plaintext = new byte[ciphertext.Length];
        try
        {
            using var aesGcm = new AesGcm(derivedKey, TagSizeBytes);
            if (schemaVersion >= 2)
            {
                var aad = BuildAssociatedData(schemaVersion, payload.Algorithm, payload.Kdf, payload.Iterations);
                aesGcm.Decrypt(nonce, ciphertext, tag, plaintext, aad);
            }
            else
            {
                aesGcm.Decrypt(nonce, ciphertext, tag, plaintext);
            }

            var json = Encoding.UTF8.GetString(plaintext);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json, StorageJsonOptions)
                ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch (AuthenticationTagMismatchException ex)
        {
            throw new CryptographicException("Invalid passphrase or corrupted encrypted API keys.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(derivedKey);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private sealed class SettingsExportEnvelope
    {
        public int SchemaVersion { get; set; }
        public DateTime ExportedAtUtc { get; set; }
        public AppThemePreference? ThemePreference { get; set; }
        public string TagSeparator { get; set; } = "/";
        public InvalidCharStrategy InvalidCharStrategy { get; set; } = InvalidCharStrategy.ReplaceWithUnderscore;
        public TrackSortOrder LastSortOrder { get; set; } = TrackSortOrder.DateAddedNewest;
        public string MusicBrainzContactEmail { get; set; } = string.Empty;
        public List<ExportedDestinationFolder>? DestinationFolders { get; set; }
        public List<SmartFolderRule>? SmartFolderRules { get; set; }
        public List<ExportedProviderPreference>? Providers { get; set; }
        public EncryptedApiKeysPayload? EncryptedApiKeys { get; set; }
    }

    private sealed class ExportedDestinationFolder
    {
        public string Label { get; set; } = string.Empty;
        public int SortOrder { get; set; }
    }

    private sealed class ExportedProviderPreference
    {
        public string Id { get; set; } = string.Empty;
        public bool IsEnabled { get; set; }
        public int Priority { get; set; }
    }

    private sealed class EncryptedApiKeysPayload
    {
        public string Algorithm { get; set; } = "AES-256-GCM";
        public string Kdf { get; set; } = "PBKDF2-SHA256";
        public int Iterations { get; set; }
        public string SaltBase64 { get; set; } = string.Empty;
        public string NonceBase64 { get; set; } = string.Empty;
        public string TagBase64 { get; set; } = string.Empty;
        public string CiphertextBase64 { get; set; } = string.Empty;
    }
}
