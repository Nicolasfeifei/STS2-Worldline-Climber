using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CombatSolver.RunPilot.Data;

public sealed record CodexSyncResult(
    string Character,
    bool Success,
    string? Error,
    CodexSnapshot Snapshot);

public sealed class CodexDataStore : IDisposable
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    private readonly string _cacheDirectory;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Uri _baseAddress;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CodexSnapshot _snapshot = CodexSnapshot.Empty;
    private bool _disposed;

    public CodexDataStore(
        string cacheDirectory,
        HttpClient? httpClient = null,
        Uri? baseAddress = null)
    {
        if (string.IsNullOrWhiteSpace(cacheDirectory))
        {
            throw new ArgumentException("A cache directory is required.", nameof(cacheDirectory));
        }

        _cacheDirectory = Path.GetFullPath(cacheDirectory);
        _httpClient = httpClient ?? new HttpClient();
        _ownsHttpClient = httpClient is null;
        if (_ownsHttpClient)
        {
            _httpClient.Timeout = RequestTimeout;
        }

        if (!_httpClient.DefaultRequestHeaders.UserAgent.Any())
        {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("CombatSolver-RunPilot/1.0 (anonymous Codex metrics)");
        }

        _baseAddress = baseAddress ?? new Uri("https://spire-codex.com/", UriKind.Absolute);
        if (!_baseAddress.IsAbsoluteUri)
        {
            throw new ArgumentException("The Codex base address must be absolute.", nameof(baseAddress));
        }
    }

    public string CacheFilePath => Path.Combine(_cacheDirectory, "codex-cache.json");
    public CodexSnapshot Snapshot => Volatile.Read(ref _snapshot);

    public async Task<CodexSnapshot> LoadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(CacheFilePath))
            {
                return Snapshot;
            }

            try
            {
                await using var stream = new FileStream(
                    CacheFilePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    4096,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                var disk = await JsonSerializer.DeserializeAsync<CodexDiskSnapshot>(stream, JsonOptions, cancellationToken)
                    .ConfigureAwait(false);
                if (disk is not null && disk.Version == 1)
                {
                    Volatile.Write(ref _snapshot, disk.ToSnapshot());
                }
            }
            catch (Exception error) when (IsRecoverableCacheError(error) && !cancellationToken.IsCancellationRequested)
            {
                // A partial write, truncated JSON, or an unavailable file must not disable offline policy.
            }

            return Snapshot;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(CodexSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WriteCoreAsync(snapshot, cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _snapshot, snapshot);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<CodexSyncResult> SyncAsync(string character, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var normalizedCharacter = NormalizeCharacter(character);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var escapedCharacter = Uri.EscapeDataString(normalizedCharacter);
            var characterQuery = $"?character={escapedCharacter}&bracket=solo&lang=zhs";
            var globalQuery = "?bracket=solo&lang=zhs";

            var cards = await GetRequiredAsync<CodexCardsResponse>(
                "api/runs/metrics/cards" + characterQuery, cancellationToken).ConfigureAwait(false);
            var relics = await GetRequiredAsync<CodexRelicsResponse>(
                "api/runs/metrics/relics" + characterQuery, cancellationToken).ConfigureAwait(false);
            var upgrades = await GetRequiredAsync<CodexUpgradesResponse>(
                "api/runs/metrics/upgrades" + characterQuery, cancellationToken).ConfigureAwait(false);
            var shops = await GetRequiredAsync<CodexShopsResponse>(
                "api/runs/metrics/shops" + globalQuery, cancellationToken).ConfigureAwait(false);
            var events = await GetRequiredAsync<CodexEventsResponse>(
                "api/runs/metrics/events" + globalQuery, cancellationToken).ConfigureAwait(false);
            var campfires = await GetRequiredAsync<CodexCampfiresResponse>(
                "api/runs/metrics/campfires" + globalQuery, cancellationToken).ConfigureAwait(false);
            var eventDefinitions = await GetRequiredAsync<List<CodexEventDefinition>>(
                "api/events?lang=eng", cancellationToken).ConfigureAwait(false);
            var cardDefinitions = await GetRequiredAsync<List<CodexCardDefinition>>(
                "api/cards?lang=eng", cancellationToken).ConfigureAwait(false);

            var syncedAt = DateTimeOffset.UtcNow;
            var characterCache = new CodexCharacterCache
            {
                Character = normalizedCharacter,
                SyncedAt = syncedAt,
                Cards = cards,
                Relics = relics,
                Upgrades = upgrades
            };
            var globalCache = new CodexGlobalCache
            {
                SyncedAt = syncedAt,
                Shops = shops,
                Events = events,
                Campfires = campfires,
                EventDefinitions = eventDefinitions,
                CardDefinitions = cardDefinitions
            };
            var next = Snapshot.WithSync(characterCache, globalCache);

            // Nothing is persisted or published until every required request has succeeded.
            await WriteCoreAsync(next, cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _snapshot, next);
            return new CodexSyncResult(normalizedCharacter, true, null, next);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (IsSyncError(error))
        {
            return new CodexSyncResult(normalizedCharacter, false, error.Message, Snapshot);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }

        _gate.Dispose();
    }

    private async Task<T> GetRequiredAsync<T>(string relativePath, CancellationToken cancellationToken)
        where T : class
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        var uri = new Uri(_baseAddress, relativePath);
        using var response = await _httpClient.GetAsync(
            uri,
            HttpCompletionOption.ResponseHeadersRead,
            timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        var value = await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, timeout.Token).ConfigureAwait(false);
        return value ?? throw new JsonException($"Codex returned an empty {typeof(T).Name} response.");
    }

    private async Task WriteCoreAsync(CodexSnapshot snapshot, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_cacheDirectory);
        var temporaryPath = CacheFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(
                    stream,
                    CodexDiskSnapshot.From(snapshot),
                    JsonOptions,
                    cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            // The temporary file is on the same volume, so replacement is a single-file atomic rename.
            File.Move(temporaryPath, CacheFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static string NormalizeCharacter(string character)
    {
        if (string.IsNullOrWhiteSpace(character))
        {
            throw new ArgumentException("A character is required.", nameof(character));
        }

        var normalized = character.Trim();
        int separator = normalized.LastIndexOf('.');
        if (separator >= 0 && separator + 1 < normalized.Length)
            normalized = normalized[(separator + 1)..];
        normalized = normalized.ToLowerInvariant();
        var chars = normalized.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray();
        return new string(chars);
    }

    private static bool IsRecoverableCacheError(Exception error) => error is
        JsonException or IOException or UnauthorizedAccessException or NotSupportedException;

    private static bool IsSyncError(Exception error) => error is
        HttpRequestException or TaskCanceledException or JsonException or IOException or
        UnauthorizedAccessException or NotSupportedException;
}
