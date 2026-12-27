using System.Reflection;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Tests;

/// <summary>
/// Discovers and instantiates concrete Core service implementations from InfiniteSky.Core via reflection.
/// - Before Phase 3 merge (when no concrete class implements a given interface), TryCreate* returns null
///   so contract tests compile and pass cleanly.
/// - Once Phase 3 merges worker implementations, TryCreate* automatically discovers and exercises every
///   real implementation (and throws loudly if a discovered concrete type fails to construct).
/// - Set environment variable INFINITESKY_REQUIRE_ALL_SERVICES=1 during Phase 3 verification to fail
///   immediately if any expected Core service implementation is missing.
/// </summary>
public static class TestServiceFactory
{
    private static readonly Assembly CoreAssembly = typeof(TrackMetadata).Assembly;

    public static bool RequireAllServices =>
        string.Equals(Environment.GetEnvironmentVariable("INFINITESKY_REQUIRE_ALL_SERVICES"), "1", StringComparison.OrdinalIgnoreCase);

    public static ILrcParser? TryCreateLrcParser() =>
        TryResolveService<ILrcParser>();

    public static IFileNameService? TryCreateFileNameService() =>
        TryResolveService<IFileNameService>();

    public static ISmartFolderRuleEvaluator? TryCreateSmartFolderRuleEvaluator() =>
        TryResolveService<ISmartFolderRuleEvaluator>();

    public static ITagService? TryCreateTagService()
    {
        var deps = new Dictionary<Type, object>();
        var imageResize = TryResolveService<IImageResizeService>(deps, allowMissing: true);
        if (imageResize != null) deps[typeof(IImageResizeService)] = imageResize;
        return TryResolveService<ITagService>(deps);
    }

    public static IImageResizeService? TryCreateImageResizeService() =>
        TryResolveService<IImageResizeService>();

    public static ISettingsService? TryCreateSettingsService(
        string workingDir,
        ISecureKeyStore? keyStore = null)
    {
        var deps = BuildSharedDependencies(workingDir, keyStore: keyStore);
        return TryResolveService<ISettingsService>(deps);
    }

    public static ILibraryScanner? TryCreateLibraryScanner(
        string workingDir,
        ISettingsService? settingsService = null,
        ISecureKeyStore? keyStore = null,
        IPlatformFolderService? platformFolder = null)
    {
        var deps = BuildSharedDependencies(
            workingDir,
            settingsService: settingsService,
            keyStore: keyStore,
            platformFolder: platformFolder);
        return TryResolveService<ILibraryScanner>(deps);
    }

    public static IFileWriteService? TryCreateFileWriteService(
        string workingDir,
        ILibraryScanner? scanner = null,
        IAudioPlaybackService? playback = null,
        IPlatformFolderService? platformFolder = null)
    {
        var deps = BuildSharedDependencies(
            workingDir,
            scanner: scanner,
            playback: playback,
            platformFolder: platformFolder);
        return TryResolveService<IFileWriteService>(deps);
    }

    private static Dictionary<Type, object> BuildSharedDependencies(
        string workingDir,
        ISettingsService? settingsService = null,
        ISecureKeyStore? keyStore = null,
        ILibraryScanner? scanner = null,
        IAudioPlaybackService? playback = null,
        IPlatformFolderService? platformFolder = null)
    {
        Directory.CreateDirectory(workingDir);
        string dbPath = Path.Combine(workingDir, "infinitesky_test.db");

        var deps = new Dictionary<Type, object>
        {
            [typeof(ISecureKeyStore)] = keyStore ?? new InMemorySecureKeyStore(),
            [typeof(IAudioPlaybackService)] = playback ?? new FakeAudioPlaybackService(),
            [typeof(IPlatformFolderService)] = platformFolder ?? new FakePlatformFolderService(),
            [typeof(string)] = dbPath
        };

        // Try to instantiate LibraryDatabase if present in InfiniteSky.Core
        var dbType = CoreAssembly.GetTypes()
            .FirstOrDefault(t => t.IsClass && !t.IsAbstract && t.Name.Equals("LibraryDatabase", StringComparison.Ordinal));
        if (dbType != null)
        {
            var dbInstance = InstantiateConcrete(dbType, deps, dbPath, workingDir);
            deps[dbType] = dbInstance;
        }

        var imageResize = TryResolveService<IImageResizeService>(deps, allowMissing: true);
        if (imageResize != null) deps[typeof(IImageResizeService)] = imageResize;

        var tagService = TryResolveService<ITagService>(deps, allowMissing: true);
        if (tagService != null) deps[typeof(ITagService)] = tagService;

        var fileName = TryResolveService<IFileNameService>(deps, allowMissing: true);
        if (fileName != null) deps[typeof(IFileNameService)] = fileName;

        if (settingsService != null)
        {
            deps[typeof(ISettingsService)] = settingsService;
        }
        else
        {
            var resolvedSettings = TryResolveService<ISettingsService>(deps, allowMissing: true, dbPath: dbPath, workingDir: workingDir);
            if (resolvedSettings != null) deps[typeof(ISettingsService)] = resolvedSettings;
        }

        if (scanner != null)
        {
            deps[typeof(ILibraryScanner)] = scanner;
        }

        return deps;
    }

    private static TInterface? TryResolveService<TInterface>(
        Dictionary<Type, object>? deps = null,
        bool allowMissing = false,
        string? dbPath = null,
        string? workingDir = null)
        where TInterface : class
    {
        var implType = CoreAssembly.GetTypes()
            .FirstOrDefault(t => t.IsClass && !t.IsAbstract && typeof(TInterface).IsAssignableFrom(t));

        if (implType == null)
        {
            if (RequireAllServices && !allowMissing)
            {
                throw new InvalidOperationException(
                    $"INFINITESKY_REQUIRE_ALL_SERVICES=1 is set, but no implementation of {typeof(TInterface).Name} was found in InfiniteSky.Core.");
            }
            return null;
        }

        return (TInterface)InstantiateConcrete(implType, deps ?? new Dictionary<Type, object>(), dbPath, workingDir);
    }

    private static object InstantiateConcrete(
        Type concreteType,
        Dictionary<Type, object> deps,
        string? dbPath,
        string? workingDir)
    {
        var ctors = concreteType.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .OrderByDescending(c => c.GetParameters().Length)
            .ToList();

        Exception? lastError = null;
        foreach (var ctor in ctors)
        {
            var parameters = ctor.GetParameters();
            var args = new object?[parameters.Length];
            bool canSatisfy = true;

            for (int i = 0; i < parameters.Length; i++)
            {
                var p = parameters[i];
                if (p.ParameterType == typeof(string))
                {
                    string nameLower = (p.Name ?? string.Empty).ToLowerInvariant();
                    if (nameLower.Contains("dir") || nameLower.Contains("folder"))
                    {
                        args[i] = workingDir ?? Path.GetTempPath();
                    }
                    else if (nameLower.Contains("path") || nameLower.Contains("db") || nameLower.Contains("file"))
                    {
                        args[i] = dbPath ?? Path.Combine(workingDir ?? Path.GetTempPath(), "infinitesky_test.db");
                    }
                    else if (p.HasDefaultValue)
                    {
                        args[i] = p.DefaultValue;
                    }
                    else
                    {
                        args[i] = dbPath ?? workingDir ?? string.Empty;
                    }
                }
                else if (deps.TryGetValue(p.ParameterType, out var resolved))
                {
                    args[i] = resolved;
                }
                else if (p.HasDefaultValue)
                {
                    args[i] = p.DefaultValue;
                }
                else
                {
                    // Check if any dependency in the dictionary is assignable to this parameter type
                    var match = deps.FirstOrDefault(kv => p.ParameterType.IsAssignableFrom(kv.Key)).Value;
                    if (match != null)
                    {
                        args[i] = match;
                    }
                    else
                    {
                        canSatisfy = false;
                        break;
                    }
                }
            }

            if (!canSatisfy) continue;

            try
            {
                return ctor.Invoke(args);
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        var signatures = string.Join("; ", ctors.Select(c =>
            $"({string.Join(", ", c.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}"))})"));

        throw new InvalidOperationException(
            $"Found concrete type {concreteType.FullName} but could not construct it. Constructors: {signatures}",
            lastError);
    }
}

public sealed class InMemorySecureKeyStore : ISecureKeyStore
{
    private readonly Dictionary<string, string> _keys = new(StringComparer.OrdinalIgnoreCase);

    public Task<string?> GetKeyAsync(string providerId)
    {
        _keys.TryGetValue(providerId, out var val);
        return Task.FromResult<string?>(val);
    }

    public Task SetKeyAsync(string providerId, string apiKey)
    {
        _keys[providerId] = apiKey;
        return Task.CompletedTask;
    }

    public Task RemoveKeyAsync(string providerId)
    {
        _keys.Remove(providerId);
        return Task.CompletedTask;
    }

    public Task<bool> HasKeyAsync(string providerId) =>
        Task.FromResult(_keys.ContainsKey(providerId) && !string.IsNullOrWhiteSpace(_keys[providerId]));
}

public sealed class FakeAudioPlaybackService : IAudioPlaybackService
{
    public string? CurrentFilePath { get; private set; }
    public bool IsPlaying { get; private set; }
    public TimeSpan Position { get; private set; }
    public TimeSpan Duration { get; private set; }
    public int ReleaseHandleCallCount { get; private set; }

    public event EventHandler<TimeSpan>? PositionChanged;
    public event EventHandler<bool>? PlaybackStateChanged;

    public Task LoadAsync(string filePath, CancellationToken ct = default)
    {
        CurrentFilePath = filePath;
        Position = TimeSpan.Zero;
        Duration = TimeSpan.FromSeconds(180);
        return Task.CompletedTask;
    }

    public Task PlayAsync()
    {
        IsPlaying = true;
        PlaybackStateChanged?.Invoke(this, true);
        return Task.CompletedTask;
    }

    public Task PauseAsync()
    {
        IsPlaying = false;
        PlaybackStateChanged?.Invoke(this, false);
        return Task.CompletedTask;
    }

    public Task TogglePlayPauseAsync() => IsPlaying ? PauseAsync() : PlayAsync();

    public Task SeekAsync(TimeSpan position)
    {
        Position = position;
        PositionChanged?.Invoke(this, position);
        return Task.CompletedTask;
    }

    public Task SkipRelativeAsync(TimeSpan delta) => SeekAsync(Position + delta);

    public Task ReleaseFileHandleAsync()
    {
        ReleaseHandleCallCount++;
        IsPlaying = false;
        CurrentFilePath = null;
        return Task.CompletedTask;
    }
}

public sealed class FakePlatformFolderService : IPlatformFolderService
{
    public bool IsAndroid { get; set; }
    public bool IsWindows { get; set; } = true;
    public bool AllFilesAccessGranted { get; set; } = true;
    public List<(string FilePath, string? OldFilePath)> MediaStoreNotifications { get; } = new();

    public bool HasAllFilesAccess() => AllFilesAccessGranted;
    public Task OpenAllFilesAccessSettingsAsync() => Task.CompletedTask;
    public Task<string?> PickFolderAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);
    public Task<string?> PickImageFileAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);

    public Task<FolderAccessCheckResult> CheckFolderAccessAsync(string folderPath, CancellationToken ct = default)
    {
        bool exists = Directory.Exists(folderPath);
        bool readable = exists && (!IsAndroid || AllFilesAccessGranted);
        return Task.FromResult(new FolderAccessCheckResult
        {
            Exists = exists,
            CanRead = readable,
            CanWrite = readable
        });
    }

    public Task NotifyMediaStoreAsync(string filePath, string? oldFilePath = null)
    {
        MediaStoreNotifications.Add((filePath, oldFilePath));
        return Task.CompletedTask;
    }

    public Task OpenUrlAsync(string url) => Task.CompletedTask;
}
