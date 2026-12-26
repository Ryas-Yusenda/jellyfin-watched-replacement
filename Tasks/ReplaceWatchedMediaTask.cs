using System.Security.Cryptography;
using System.Text.Json;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.WatchedReplacement.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.WatchedReplacement.Tasks;

public sealed class ReplaceWatchedMediaTask : IScheduledTask
{
    private const int PageSize = 500;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly ILogger<ReplaceWatchedMediaTask> _logger;
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly ISessionManager _sessionManager;
    private readonly IUserDataManager _userDataManager;

    public ReplaceWatchedMediaTask(
        ILogger<ReplaceWatchedMediaTask> logger,
        IUserManager userManager,
        ILibraryManager libraryManager,
        ISessionManager sessionManager,
        IUserDataManager userDataManager)
    {
        _logger = logger;
        _userManager = userManager;
        _libraryManager = libraryManager;
        _sessionManager = sessionManager;
        _userDataManager = userDataManager;
    }

    public string Name => "Replace old watched videos";
    public string Key => "WatchedVideoReplacement";
    public string Description => "Replace watched movie and episode files older than the configured threshold.";
    public string Category => "Watched Video Replacement";

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => [];

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not initialized.");
        var config = plugin.Configuration;
        var includeTypes = Validate(config);
        var user = _userManager.GetUserByName(config.Username)
            ?? throw new InvalidOperationException($"Jellyfin user not found: {config.Username}");

        var activeIds = config.ProtectActivePlayback
            ? _sessionManager.Sessions
                .Select(session => session.NowPlayingItem?.Id)
                .Where(id => id.HasValue)
                .Select(id => id.GetValueOrDefault())
                .ToHashSet()
            : new HashSet<Guid>();

        var items = GetWatchedItems(user, includeTypes, cancellationToken);
        var statePath = Path.Combine(plugin.DataFolderPath, "state.json");
        Directory.CreateDirectory(plugin.DataFolderPath);
        var state = await LoadState(statePath, cancellationToken);

        var replaced = 0;
        var skipped = 0;
        for (var start = 0; start < items.Count; start += PageSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = items.Skip(start).Take(PageSize).ToArray();
            var userData = _userDataManager.GetUserDataBatch(batch, user);

            for (var batchIndex = 0; batchIndex < batch.Length; batchIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = batch[batchIndex];
                try
                {
                    var id = item.Id.ToString();
                    if (string.IsNullOrWhiteSpace(item.Path) ||
                        !userData.TryGetValue(item.Id, out var itemData) ||
                        !IsEligible(item, itemData, config, activeIds, state))
                    {
                        skipped++;
                        continue;
                    }

                    if (config.DryRun)
                    {
                        skipped++;
                        continue;
                    }

                    await ReplaceFile(item.Path, config.PlaceholderPath, id, state, statePath, cancellationToken);
                    replaced++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    skipped++;
                    _logger.LogError(ex, "Failed to process watched item {ItemId}.", item.Id);
                }
                finally
                {
                    progress.Report((start + batchIndex + 1d) / Math.Max(items.Count, 1) * 100d);
                }
            }
        }

        if (!config.DryRun && replaced > 0)
        {
            _libraryManager.QueueLibraryScan();
        }

        _logger.LogInformation(
            "Watched Video Replacement finished. Replaced: {Replaced}; Skipped: {Skipped}; Dry-run: {DryRun}",
            replaced, skipped, config.DryRun);
    }

    private static BaseItemKind[] Validate(PluginConfiguration config)
    {
        if (string.IsNullOrWhiteSpace(config.Username))
            throw new InvalidOperationException("Target username is required.");
        if (!File.Exists(config.PlaceholderPath))
            throw new FileNotFoundException("Placeholder file was not found.", config.PlaceholderPath);
        if (string.IsNullOrEmpty(Path.GetExtension(config.PlaceholderPath)))
            throw new InvalidOperationException("Placeholder file must have an extension.");
        if (config.DaysBeforeReplace < 1)
            throw new InvalidOperationException("Days before replace must be at least 1.");
        if (config.IncludeTypes is null || config.IncludeTypes.Length == 0)
            throw new InvalidOperationException("Select at least one media type.");

        var includeTypes = new List<BaseItemKind>();
        foreach (var value in config.IncludeTypes)
        {
            if (!Enum.TryParse<BaseItemKind>(value, true, out var itemType) ||
                itemType is not (BaseItemKind.Movie or BaseItemKind.Episode))
            {
                throw new InvalidOperationException($"Unsupported media type: {value}");
            }

            if (!includeTypes.Contains(itemType))
                includeTypes.Add(itemType);
        }

        return includeTypes.ToArray();
    }

    private List<BaseItem> GetWatchedItems(
        User user,
        BaseItemKind[] includeTypes,
        CancellationToken cancellationToken)
    {
        var all = new List<BaseItem>();
        var query = new InternalItemsQuery(user)
        {
            Recursive = true,
            IncludeItemTypes = includeTypes,
            IsPlayed = true,
            EnableTotalRecordCount = true
        };
        _libraryManager.ConfigureUserAccess(query, user);

        for (var start = 0; ; start += PageSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            query.StartIndex = start;
            query.Limit = PageSize;
            var page = _libraryManager.GetItemsResult(query);
            all.AddRange(page.Items);
            if (page.Items.Count == 0 || all.Count >= page.TotalRecordCount)
                return all;
        }
    }

    private static bool IsEligible(
        BaseItem item,
        UserItemData userData,
        PluginConfiguration config,
        HashSet<Guid> activeIds,
        Dictionary<string, StateEntry> state)
    {
        if (!File.Exists(item.Path))
            return false;

        var id = item.Id.ToString();
        var placeholderExt = Path.GetExtension(config.PlaceholderPath);
        var targetPath = Path.ChangeExtension(item.Path, placeholderExt);
        if (string.Equals(Path.GetFullPath(item.Path), Path.GetFullPath(config.PlaceholderPath), StringComparison.OrdinalIgnoreCase))
            return false;
        if (config.ProtectActivePlayback && activeIds.Contains(item.Id))
            return false;
        if (!userData.Played || (config.ExcludeFavorites && userData.IsFavorite))
            return false;
        if (userData.LastPlayedDate is not { } lastPlayed ||
            lastPlayed.ToUniversalTime() > DateTime.UtcNow.AddDays(-config.DaysBeforeReplace))
            return false;

        if (state.TryGetValue(id, out var previous) &&
            string.Equals(previous.Path, targetPath, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(targetPath))
        {
            var currentHash = ComputeHash(targetPath);
            if (string.Equals(currentHash, previous.Sha256, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    private static async Task ReplaceFile(
        string sourcePath,
        string placeholderPath,
        string itemId,
        Dictionary<string, StateEntry> state,
        string statePath,
        CancellationToken cancellationToken)
    {
        var original = Path.GetFullPath(sourcePath);
        var placeholder = Path.GetFullPath(placeholderPath);
        var target = Path.ChangeExtension(original, Path.GetExtension(placeholder));
        var staged = Path.Combine(
            Path.GetDirectoryName(target)!,
            $".{Path.GetFileNameWithoutExtension(target)}.jf-{Guid.NewGuid():N}{Path.GetExtension(target)}");
        var originalBackup = original + $".backup-{Guid.NewGuid():N}";
        var targetExisted = File.Exists(target) && !string.Equals(target, original, StringComparison.OrdinalIgnoreCase);
        var targetBackup = target + $".target-backup-{Guid.NewGuid():N}";

        try
        {
            await using (var input = new FileStream(placeholder, FileMode.Open, FileAccess.Read, FileShare.Read))
            await using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await input.CopyToAsync(output, cancellationToken);

            if (!File.Exists(staged) || new FileInfo(staged).Length == 0)
                throw new IOException("Staged placeholder is empty.");

            File.Move(original, originalBackup);
            if (targetExisted)
                File.Move(target, targetBackup);

            try
            {
                File.Move(staged, target);
                if (!File.Exists(target) || new FileInfo(target).Length == 0)
                    throw new IOException("Placeholder installation failed.");
            }
            catch
            {
                if (File.Exists(target))
                    File.Delete(target);
                if (targetExisted && File.Exists(targetBackup))
                    File.Move(targetBackup, target);
                File.Move(originalBackup, original);
                throw;
            }

            state[itemId] = new StateEntry
            {
                Path = target,
                OriginalPath = original,
                Sha256 = ComputeHash(target),
                ReplacedAt = DateTimeOffset.UtcNow
            };
            await SaveState(statePath, state, cancellationToken);

            File.Delete(originalBackup);
            if (targetExisted && File.Exists(targetBackup))
                File.Delete(targetBackup);
        }
        finally
        {
            if (File.Exists(staged))
                File.Delete(staged);
        }
    }

    private static string ComputeHash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static async Task<Dictionary<string, StateEntry>> LoadState(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
            return new Dictionary<string, StateEntry>(StringComparer.OrdinalIgnoreCase);
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<Dictionary<string, StateEntry>>(stream, JsonOptions, cancellationToken)
               ?? new Dictionary<string, StateEntry>(StringComparer.OrdinalIgnoreCase);
    }

    private static async Task SaveState(
        string path,
        Dictionary<string, StateEntry> state,
        CancellationToken cancellationToken)
    {
        var temp = path + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(
                stream,
                state,
                new JsonSerializerOptions { WriteIndented = true },
                cancellationToken);
        File.Move(temp, path, true);
    }

    private sealed class StateEntry
    {
        public string Path { get; set; } = "";
        public string OriginalPath { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public DateTimeOffset ReplacedAt { get; set; }
    }
}
