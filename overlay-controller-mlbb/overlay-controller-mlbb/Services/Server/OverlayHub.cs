using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.AspNetCore.SignalR;
using MlbbOverlay.Models;

namespace MlbbOverlay.Services;

public class ClientTracker : ObservableObject
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Name, (string? Id, bool Rendered) Base, (string? Id, bool Rendered) Event)> _sources = new();
    private int _count;
    public int Count => Volatile.Read(ref _count);
    public bool HasSources => !_sources.IsEmpty;
    public bool HasSource(string name) => _sources.Values.Any(source => source.Name == name);

    public void Register(string connection, string name) => _sources[connection] = (name, default, default);

    public void Report(string connection, string id, string layer, bool rendered)
    {
        if (_sources.TryGetValue(connection, out var source))
            _sources.TryUpdate(connection, layer == OverlayLayers.Event
                ? (source.Name, source.Base, (id, rendered))
                : (source.Name, (id, rendered), source.Event), source);
    }

    public string StatusFor(string? id, string? layer)
    {
        var sources = _sources.Values.ToArray();
        if (sources.Length == 0) return "No named OBS source connected";
        return string.Join(" · ", sources.OrderBy(s => s.Name).Select(s =>
        {
            var receipt = layer == OverlayLayers.Event ? s.Event : s.Base;
            return s.Name + (id == null ? " connected" : receipt.Id != id ? " waiting" : receipt.Rendered ? " rendered" : " graphic unavailable");
        }));
    }

    public void Add()
    {
        Interlocked.Increment(ref _count);
        OnPropertyChanged(nameof(Count));
    }

    public void Remove(string connection)
    {
        _sources.TryRemove(connection, out _);
        Interlocked.Decrement(ref _count);
        OnPropertyChanged(nameof(Count));
    }
}

public class SnapshotSource(Func<bool, SnapshotMessage> get)
{
    public SnapshotMessage Get(bool rehearsal) => get(rehearsal);
}

public class OverlayHub(SnapshotSource snapshots, ClientTracker clients) : Hub
{
    public const string Broadcast = "broadcast";
    public const string Rehearsal = "rehearsal";
    private bool IsRehearsal => Context.GetHttpContext()?.Request.Query["mode"].ToString() == Rehearsal;

    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, IsRehearsal ? Rehearsal : Broadcast);
        var name = Context.GetHttpContext()?.Request.Query["source"].ToString().Trim();
        if (!IsRehearsal && !string.IsNullOrEmpty(name) && name.Length <= 60)
            clients.Register(Context.ConnectionId, name);
        clients.Add();
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        clients.Remove(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    public SnapshotMessage RequestSnapshot() => snapshots.Get(IsRehearsal);

    public void ReportRender(string id, string layer, bool rendered) => clients.Report(Context.ConnectionId, id, layer, rendered);
}
