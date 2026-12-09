using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace BetterPosters;

/// <summary>
/// A small key / value file in the plugin's data folder (what each title got, pins...): read the first time it's
/// used, written a few seconds after the last change (a run can change thousands of entries), always as a whole new
/// file swapped in, so a crash never leaves half a file.
/// </summary>
/// <typeparam name="TKey">The key type.</typeparam>
/// <typeparam name="TValue">The value type.</typeparam>
public sealed class JsonStore<TKey, TValue> : IFlushable
    where TKey : notnull
{
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(5);
    private readonly string _fileName;
    private readonly object _lock = new();
    private ConcurrentDictionary<TKey, TValue>? _data;
    private Timer? _timer;
    private bool _dirty;

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonStore{TKey, TValue}"/> class.
    /// </summary>
    /// <param name="fileName">The file's name in the data folder ("applied.json").</param>
    public JsonStore(string fileName)
    {
        _fileName = fileName;
        Stores.Register(this);
    }

    /// <summary>Gets the file's path.</summary>
    public string FilePath => Path.Combine(Stores.Folder ?? Plugin.Instance?.DataFolderPath ?? Path.GetTempPath(), _fileName);

    /// <summary>Gets how many entries there are.</summary>
    public int Count => Data.Count;

    /// <summary>Gets the keys.</summary>
    public IReadOnlyList<TKey> Keys => Data.Keys.ToList();

    private ConcurrentDictionary<TKey, TValue> Data
    {
        get
        {
            if (_data is not null)
            {
                return _data;
            }

            lock (_lock)
            {
                if (_data is null)
                {
                    var data = new ConcurrentDictionary<TKey, TValue>();
                    try
                    {
                        if (File.Exists(FilePath) && JsonSerializer.Deserialize<Dictionary<TKey, TValue>>(File.ReadAllText(FilePath)) is { } read)
                        {
                            foreach (var kv in read)
                            {
                                data[kv.Key] = kv.Value;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
                    {
                        // unreadable: start over (the next run checks every title again)
                    }

                    _data = data;
                }

                return _data;
            }
        }
    }

    /// <summary>Gets an entry.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">Its value.</param>
    /// <returns>True when there is one.</returns>
    public bool TryGet(TKey key, out TValue value) => Data.TryGetValue(key, out value!);

    /// <summary>Whether there's an entry.</summary>
    /// <param name="key">The key.</param>
    /// <returns>True when there is.</returns>
    public bool Contains(TKey key) => Data.ContainsKey(key);

    /// <summary>Sets an entry.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">Its value.</param>
    public void Set(TKey key, TValue value)
    {
        Data[key] = value;
        Changed();
    }

    /// <summary>Removes an entry.</summary>
    /// <param name="key">The key.</param>
    /// <returns>True when there was one.</returns>
    public bool Remove(TKey key)
    {
        if (!Data.TryRemove(key, out _))
        {
            return false;
        }

        Changed();
        return true;
    }

    /// <summary>Removes every entry.</summary>
    public void Clear()
    {
        Data.Clear();
        Changed();
    }

    /// <summary>Reads the file again on next use (tests).</summary>
    public void Reload()
    {
        lock (_lock)
        {
            _data = null;
            _dirty = false;
        }
    }

    /// <inheritdoc />
    public void Flush()
    {
        lock (_lock)
        {
            if (!_dirty || _data is null)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_data.ToDictionary(kv => kv.Key, kv => kv.Value)));
                File.Move(tmp, FilePath, true);
                _dirty = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // tried again on the next change
            }
        }
    }

    private void Changed()
    {
        lock (_lock)
        {
            _dirty = true;
            _timer ??= new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
            _timer.Change(Delay, Timeout.InfiniteTimeSpan);
        }
    }
}

/// <summary>Something with changes to write to disk.</summary>
public interface IFlushable
{
    /// <summary>Writes pending changes now.</summary>
    void Flush();
}

/// <summary>Every store, so they can all be written when Jellyfin shuts down.</summary>
public static class Stores
{
    private static readonly ConcurrentBag<IFlushable> All = [];

    /// <summary>Gets or sets the folder the files live in (the plugin's data folder unless a test sets it).</summary>
    public static string? Folder { get; set; }

    /// <summary>Adds a store.</summary>
    /// <param name="store">The store.</param>
    public static void Register(IFlushable store) => All.Add(store);

    /// <summary>Writes every store's pending changes.</summary>
    public static void FlushAll()
    {
        foreach (var store in All)
        {
            store.Flush();
        }
    }
}
