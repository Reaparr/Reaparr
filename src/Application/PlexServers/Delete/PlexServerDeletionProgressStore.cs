using System.Collections.Concurrent;

namespace Reaparr.Application;

// Quartz persists the initial request. Keep changing progress local to the executing fire instead of
// taking the SQLite writer lock again for every batch.
public sealed class PlexServerDeletionProgressStore
{
    private readonly ConcurrentDictionary<string, DeletePlexServerJobUpdateDTO> _running = new();

    internal void Set(string fireId, DeletePlexServerJobUpdateDTO payload) => _running[fireId] = payload;

    internal DeletePlexServerJobUpdateDTO? Get(string fireId) => _running.GetValueOrDefault(fireId);

    internal void Remove(string fireId) => _running.TryRemove(fireId, out _);
}
