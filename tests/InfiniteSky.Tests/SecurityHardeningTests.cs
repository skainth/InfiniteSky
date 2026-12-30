using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Scanner;
using InfiniteSky.Core.Services.Security;
using InfiniteSky.Core.Services.Tagging;
using Xunit;

namespace InfiniteSky.Tests;

public class SecurityHardeningTests
{
    [Theory]
    [InlineData("https://example.com/cover.jpg", true)]
    [InlineData("https://coverartarchive.org/release/abc/123.jpg", true)]
    [InlineData("http://example.com/cover.jpg", false)]
    [InlineData("file:///C:/Windows/System32/drivers/etc/hosts", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https://user:pass@example.com/cover.jpg", false)]
    [InlineData("", false)]
    [InlineData("not a url", false)]
    public void UrlSecurityHelper_IsSafeHttpsUrl_ValidatesStrictly(string url, bool expected)
    {
        Assert.Equal(expected, UrlSecurityHelper.IsSafeHttpsUrl(url, out _));
    }

    [Fact]
    public void UrlSecurityHelper_TryUpgradeTrustedProviderUrl_UpgradesKnownCdnsAndRejectsOthers()
    {
        Assert.True(UrlSecurityHelper.TryUpgradeTrustedProviderUrl(
            "http://coverartarchive.org/release/123/front.jpg", out var upgraded));
        Assert.Equal("https://coverartarchive.org/release/123/front.jpg", upgraded);

        Assert.True(UrlSecurityHelper.TryUpgradeTrustedProviderUrl(
            "http://ia800100.us.archive.org/0/items/cover.jpg", out upgraded));
        Assert.StartsWith("https://", upgraded);

        Assert.False(UrlSecurityHelper.TryUpgradeTrustedProviderUrl(
            "http://evil.example.com/cover.jpg", out _));
        Assert.False(UrlSecurityHelper.TryUpgradeTrustedProviderUrl(
            "file:///tmp/cover.jpg", out _));
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("192.168.1.10", true)]
    [InlineData("169.254.169.254", true)]
    [InlineData("100.64.0.1", true)]
    [InlineData("fc00::1", true)]
    [InlineData("fd12:3456::1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("::ffff:192.168.1.1", true)]
    [InlineData("93.184.216.34", false)]
    [InlineData("1.1.1.1", false)]
    public void UrlSecurityHelper_IsDisallowedIpAddress_BlocksInternalRanges(string ipText, bool expectedDisallowed)
    {
        var ip = IPAddress.Parse(ipText);
        Assert.Equal(expectedDisallowed, UrlSecurityHelper.IsDisallowedIpAddress(ip));
    }

    [Fact]
    public async Task UrlSecurityHelper_IsSafePublicHttpsUrlAsync_BlocksLocalhostAndLoopback()
    {
        Assert.False(await UrlSecurityHelper.IsSafePublicHttpsUrlAsync(new Uri("https://localhost/cover.jpg")));
        Assert.False(await UrlSecurityHelper.IsSafePublicHttpsUrlAsync(new Uri("https://127.0.0.1/cover.jpg")));
        Assert.False(await UrlSecurityHelper.IsSafePublicHttpsUrlAsync(new Uri("https://169.254.169.254/latest/meta-data/")));
        Assert.False(await UrlSecurityHelper.IsSafePublicHttpsUrlAsync(new Uri("http://93.184.216.34/cover.jpg")));
        Assert.False(await UrlSecurityHelper.IsSafePublicHttpsUrlAsync(new Uri("https://service.internal/img.png")));
    }

    [Fact]
    public void ErrorSanitizer_RedactsSensitiveQueryParamsAndHeaders()
    {
        var raw = "GET https://ws.audioscrobbler.com/2.0/?method=track.getInfo&api_key=SECRET123&format=json failed; " +
                  "apikey=MXM999&client=ACID456&token=DISC789 " +
                  "Authorization: Discogs token=RAWHEADER";

        var sanitized = ErrorSanitizer.SanitizeMessage(raw);

        Assert.DoesNotContain("SECRET123", sanitized);
        Assert.DoesNotContain("MXM999", sanitized);
        Assert.DoesNotContain("ACID456", sanitized);
        Assert.DoesNotContain("DISC789", sanitized);
        Assert.DoesNotContain("RAWHEADER", sanitized);
        Assert.Contains("[REDACTED]", sanitized);
    }

    [Fact]
    public void SkiaImageResizeService_RejectsOversizedDimensionsAndPayloadsBeforeDecode()
    {
        var svc = new SkiaImageResizeService();

        Assert.False(SkiaImageResizeService.IsSafeImageDimensions(0, 100));
        Assert.False(SkiaImageResizeService.IsSafeImageDimensions(12_001, 100));
        Assert.False(SkiaImageResizeService.IsSafeImageDimensions(10_000, 10_000)); // 100 MP > 64 MP
        Assert.True(SkiaImageResizeService.IsSafeImageDimensions(3000, 3000));

        // Craft a minimal PNG header claiming 20,000 x 20,000 pixels (decompression bomb header).
        var bombPng = new byte[24];
        byte[] sig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        sig.CopyTo(bombPng, 0);
        bombPng[11] = 13; // IHDR length
        Encoding.ASCII.GetBytes("IHDR").CopyTo(bombPng, 12);
        BitConverter.GetBytes(IPAddress.HostToNetworkOrder(20_000)).CopyTo(bombPng, 16);
        BitConverter.GetBytes(IPAddress.HostToNetworkOrder(20_000)).CopyTo(bombPng, 20);

        Assert.Null(svc.NormalizeToEmbeddableImage(bombPng));
        Assert.Throws<InvalidOperationException>(() => svc.EnsureWithinLimit(bombPng, "image/png"));

        var oversized = new byte[SkiaImageResizeService.MaxInputImageBytes + 1];
        Assert.Null(svc.NormalizeToEmbeddableImage(oversized));
        Assert.Throws<InvalidOperationException>(() => svc.EnsureWithinLimit(oversized, "image/jpeg"));
    }

    [Fact]
    public async Task SettingsService_ExportsSchemaV2With600kIterationsAndAad_AndRejectsTampering()
    {
        using var temp = new TempTestDirectory("SettingsV2");
        var keyStore = new InMemorySecureKeyStore();
        await keyStore.SetKeyAsync("acoustid", "ACOUSTID-V2-SECRET");
        await keyStore.SetKeyAsync("lastfm", "LASTFM-V2-SECRET");

        var settingsService = TestServiceFactory.TryCreateSettingsService(temp.Combine("app1"), keyStore);
        Assert.NotNull(settingsService);

        // Short passphrase rejected
        await Assert.ThrowsAsync<ArgumentException>(() =>
            settingsService!.ExportSettingsJsonAsync(includeApiKeys: true, passphrase: "short"));

        var exported = await settingsService!.ExportSettingsJsonAsync(includeApiKeys: true, passphrase: "strong-test-passphrase");
        using var doc = JsonDocument.Parse(exported);
        Assert.Equal(2, doc.RootElement.GetProperty("SchemaVersion").GetInt32());
        var enc = doc.RootElement.GetProperty("EncryptedApiKeys");
        Assert.Equal(600_000, enc.GetProperty("Iterations").GetInt32());
        Assert.Equal("AES-256-GCM", enc.GetProperty("Algorithm").GetString());
        Assert.Equal("PBKDF2-SHA256", enc.GetProperty("Kdf").GetString());

        // Excessively high Iterations rejected immediately (no CPU DoS)
        var highIterJson = exported.Replace("600000", "5000000");
        await Assert.ThrowsAsync<CryptographicException>(() =>
            settingsService.ImportSettingsJsonAsync(highIterJson, passphrase: "strong-test-passphrase"));

        // Tampered algorithm rejected
        var badAlgoJson = exported.Replace("AES-256-GCM", "AES-128-CBC");
        await Assert.ThrowsAsync<CryptographicException>(() =>
            settingsService.ImportSettingsJsonAsync(badAlgoJson, passphrase: "strong-test-passphrase"));

        // Tampered AAD (changing SchemaVersion 2 -> 3) fails GCM authentication
        var badSchemaJson = exported.Replace("\"SchemaVersion\": 2", "\"SchemaVersion\": 3");
        await Assert.ThrowsAsync<CryptographicException>(() =>
            settingsService.ImportSettingsJsonAsync(badSchemaJson, passphrase: "strong-test-passphrase"));

        // Oversized JSON rejected
        var giantJson = new string('a', 1_100_000);
        await Assert.ThrowsAsync<FormatException>(() =>
            settingsService.ImportSettingsJsonAsync(giantJson));

        // Round-trip succeeds on fresh store
        var freshStore = new InMemorySecureKeyStore();
        var freshSvc = TestServiceFactory.TryCreateSettingsService(temp.Combine("app2"), freshStore)!;
        await freshSvc.ImportSettingsJsonAsync(exported, passphrase: "strong-test-passphrase");
        Assert.Equal("ACOUSTID-V2-SECRET", await freshStore.GetKeyAsync("acoustid"));
        Assert.Equal("LASTFM-V2-SECRET", await freshStore.GetKeyAsync("lastfm"));
    }

    [Fact]
    public async Task SettingsService_ImportsLegacyV1AndIgnoresUnknownProviderKeys()
    {
        using var temp = new TempTestDirectory("SettingsLegacyV1");
        const string passphrase = "legacy-test-passphrase";
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var key = Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, 100_000, HashAlgorithmName.SHA256, 32);

        var rawKeys = new Dictionary<string, string>
        {
            ["discogs"] = "VALID-DISCOGS-TOKEN",
            ["evil_injected_provider"] = "SHOULD-BE-IGNORED"
        };
        var plaintext = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(rawKeys));
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        using (var gcm = new AesGcm(key, 16))
        {
            // Legacy v1 had no AAD
            gcm.Encrypt(nonce, plaintext, ciphertext, tag);
        }

        var legacyJson = JsonSerializer.Serialize(new
        {
            SchemaVersion = 1,
            TagSeparator = "/",
            InvalidCharStrategy = "ReplaceWithUnderscore",
            LastSortOrder = "DateAddedNewest",
            MusicBrainzContactEmail = "",
            EncryptedApiKeys = new
            {
                Algorithm = "AES-256-GCM",
                Kdf = "PBKDF2-SHA256",
                Iterations = 100_000,
                SaltBase64 = Convert.ToBase64String(salt),
                NonceBase64 = Convert.ToBase64String(nonce),
                TagBase64 = Convert.ToBase64String(tag),
                CiphertextBase64 = Convert.ToBase64String(ciphertext)
            }
        });

        var keyStore = new InMemorySecureKeyStore();
        var settingsSvc = TestServiceFactory.TryCreateSettingsService(temp.Combine("app"), keyStore)!;
        await settingsSvc.ImportSettingsJsonAsync(legacyJson, passphrase);

        Assert.Equal("VALID-DISCOGS-TOKEN", await keyStore.GetKeyAsync("discogs"));
        Assert.Null(await keyStore.GetKeyAsync("evil_injected_provider"));
    }

    [Fact]
    public async Task SafeFileWriteService_CustomFileNameWithTraversal_StaysInsideDestinationFolder()
    {
        using var temp = new TempTestDirectory("SafeWriteContainment");
        var dataDir = temp.Combine("appdata");
        var musicDir = temp.Combine("music");
        var destDir = temp.Combine("dest");
        Directory.CreateDirectory(destDir);

        var sourcePath = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "song.mp3"));
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir);
        var writer = TestServiceFactory.TryCreateFileWriteService(dataDir, scanner: scanner);
        var tagSvc = TestServiceFactory.TryCreateTagService();
        if (writer == null || tagSvc == null) return;

        var meta = tagSvc.ReadMetadata(sourcePath);
        meta.Title = "Safe Song";
        meta.Artists = new List<string> { "Safe Artist" };

        var info = new FileInfo(sourcePath);
        var result = await writer.SaveAndMoveAsync(new FileWriteRequest
        {
            OriginalFilePath = sourcePath,
            OpenedFileLastModifiedUtc = info.LastWriteTimeUtc,
            OpenedFileSizeBytes = info.Length,
            Metadata = meta,
            DestinationFolderPath = destDir,
            RenameFile = true,
            CustomTargetFileName = "../../escaped.mp3",
            CollisionAction = FileCollisionAction.AppendNumber
        });

        Assert.Equal(FileWriteStatus.Success, result.Status);
        Assert.NotNull(result.FinalFilePath);
        Assert.StartsWith(
            Path.GetFullPath(destDir) + Path.DirectorySeparatorChar,
            Path.GetFullPath(result.FinalFilePath!),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LibraryScannerService_SkipsDirectorySymlinksWhenSupported()
    {
        using var temp = new TempTestDirectory("ScannerSymlinkGuard");
        var dataDir = temp.Combine("appdata");
        var musicDir = temp.Combine("music");
        var outsideDir = temp.Combine("outside");
        TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "inside.mp3"));
        TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(outsideDir, "outside.mp3"));

        var linkPath = Path.Combine(musicDir, "linked_outside");
        var symlinkCreated = false;
        try
        {
            Directory.CreateSymbolicLink(linkPath, outsideDir);
            symlinkCreated = true;
        }
        catch
        {
            // Non-elevated Windows may disallow directory symlinks; still verify normal scan works.
        }

        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir);
        if (scanner == null) return;

        var result = await scanner.ScanFolderAsync(new SourceFolderConfig { Path = musicDir, IsAccessible = true });
        Assert.Equal(1, result.AddedFiles);

        if (symlinkCreated)
        {
            var tracks = await scanner.QueryTracksAsync();
            Assert.Single(tracks);
            Assert.Equal("inside.mp3", tracks[0].FileName);
        }
    }
}
