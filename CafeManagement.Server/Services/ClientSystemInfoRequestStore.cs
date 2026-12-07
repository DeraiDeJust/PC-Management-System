using System.Collections.Concurrent;
using CafeManagement.Application.DTOs;

namespace CafeManagement.Server.Services;

public sealed class ClientSystemInfoRequestStore
{
    private readonly ConcurrentDictionary<Guid, PendingRequest> _pendingRequests = new();
    private readonly ConcurrentDictionary<int, CachedClientSystemInfo> _cachedInfo = new();

    public PendingClientSystemInfoRequest Begin(int clientId)
    {
        var requestId = Guid.NewGuid();
        var completion = new TaskCompletionSource<ClientSystemInfoDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingRequests[requestId] = new PendingRequest(clientId, completion);
        return new PendingClientSystemInfoRequest(requestId, completion.Task);
    }

    public bool TryComplete(int clientId, Guid requestId, ClientSystemInfoDto systemInfo)
    {
        SetCached(clientId, systemInfo);
        return _pendingRequests.TryGetValue(requestId, out var pendingRequest)
            && pendingRequest.ClientId == clientId
            && pendingRequest.Completion.TrySetResult(systemInfo);
    }

    public void SetCached(int clientId, ClientSystemInfoDto systemInfo)
    {
        _cachedInfo[clientId] = new CachedClientSystemInfo(systemInfo, DateTime.UtcNow);
    }

    public CachedClientSystemInfo? GetCached(int clientId)
    {
        return _cachedInfo.TryGetValue(clientId, out var cached) ? cached : null;
    }

    public void Remove(Guid requestId)
    {
        _pendingRequests.TryRemove(requestId, out _);
    }

    private sealed record PendingRequest(
        int ClientId,
        TaskCompletionSource<ClientSystemInfoDto> Completion);
}

public sealed record CachedClientSystemInfo(
    ClientSystemInfoDto SystemInfo,
    DateTime CachedAt);

public sealed record PendingClientSystemInfoRequest(
    Guid RequestId,
    Task<ClientSystemInfoDto> Response);