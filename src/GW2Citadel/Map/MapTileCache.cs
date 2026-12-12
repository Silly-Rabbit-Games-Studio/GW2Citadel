using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace GW2Citadel.Map;

public sealed class MapTileCache
{
    private static readonly TimeSpan MaximumTileAge = TimeSpan.FromMinutes(10);
    private readonly HttpClient _http;
    private readonly string _root;
    private readonly ConcurrentDictionary<MapTileKey, SemaphoreSlim> _locks = new();

    public MapTileCache(HttpClient http, string root)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _root = Path.GetFullPath(root ?? throw new ArgumentNullException(nameof(root)));
    }

    public async Task<string?> GetTilePathAsync(MapTileKey key, CancellationToken token, uint gameBuild = 0)
    {
        if (!key.IsValid) return null;
        token.ThrowIfCancellationRequested();
        string path = GetPath(key, gameBuild);
        if (IsFreshCachedJpeg(path))
        {
            File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
            return path;
        }

        SemaphoreSlim gate = _locks.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (IsFreshCachedJpeg(path))
            {
                File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
                return path;
            }

            token.ThrowIfCancellationRequested();
            var uri = new Uri($"https://tiles.guildwars2.com/{key.ContinentId}/{key.Floor}/{key.Zoom}/{key.X}/{key.Y}.jpg");
            using HttpResponseMessage response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return IsCachedJpeg(path) ? path : null;
            byte[] bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) return IsCachedJpeg(path) ? path : null;

            string? directory = Path.GetDirectoryName(path);
            if (directory is null) return null;
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            try
            {
                await File.WriteAllBytesAsync(temporary, bytes, token).ConfigureAwait(false);
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            return path;
        }
        catch (HttpRequestException)
        {
            return IsCachedJpeg(path) ? path : null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return IsCachedJpeg(path) ? path : null;
        }
        catch (IOException)
        {
            return IsCachedJpeg(path) ? path : null;
        }
        finally
        {
            gate.Release();
        }
    }

    public Task PruneAsync(long maximumBytes, CancellationToken token)
    {
        if (maximumBytes < 0) throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        if (!Directory.Exists(_root)) return Task.CompletedTask;
        var files = new DirectoryInfo(_root).EnumerateFiles("*.jpg", SearchOption.AllDirectories)
            .OrderBy(file => file.LastAccessTimeUtc).ToList();
        long total = files.Sum(file => file.Length);
        foreach (FileInfo file in files)
        {
            token.ThrowIfCancellationRequested();
            if (total <= maximumBytes) break;
            long length = file.Length;
            try
            {
                file.Delete();
                total -= length;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return Task.CompletedTask;
    }

    private string GetPath(MapTileKey key, uint gameBuild)
    {
        string root = gameBuild == 0 ? _root : Path.Combine(_root, $"build-{gameBuild}");
        return Path.Combine(root, key.ContinentId.ToString(), key.Floor.ToString(), key.Zoom.ToString(), key.X.ToString(), $"{key.Y}.jpg");
    }

    private static bool IsFreshCachedJpeg(string path) =>
        IsCachedJpeg(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < MaximumTileAge;

    private static bool IsCachedJpeg(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return stream.Length >= 4 && stream.ReadByte() == 0xFF && stream.ReadByte() == 0xD8;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
