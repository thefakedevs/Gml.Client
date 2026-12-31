using System;
using System.Diagnostics;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using System.Threading;
using Gml.Client.Interfaces;
using Gml.Client.Models;
using Microsoft.AspNetCore.SignalR.Client;

namespace Gml.Client.Helpers;

public class SignalRConnect : IDisposable, IAsyncDisposable
{
    private readonly string _address;
    private readonly ISubject<bool> _profilesChanged = new Subject<bool>();
    private readonly ILauncherUser _launcherUser;
    private HubConnection _hubConnection;

    public SignalRConnect(string address, ILauncherUser launcherUser)
    {
        _address = address;
        _launcherUser = launcherUser;
    }

    public IObservable<bool> ProfilesChanges => _profilesChanged;

    public async ValueTask DisposeAsync()
    {
        await _hubConnection.DisposeAsync();
    }

    public void Dispose()
    {
        _ = DisposeAsync();
    }

    public async Task BuildAndConnect()
    {
        _hubConnection = new HubConnectionBuilder()
            .WithUrl(_address, options =>
                options.AccessTokenProvider = () => Task.FromResult<string?>(_launcherUser.AccessToken))
            .WithAutomaticReconnect()
            .Build();
        await Connect();
        CreateListeners();
    }

    private async Task Connect()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _hubConnection.StartAsync(timeout.Token);
            Debug.WriteLine("SignalR connection established");
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"SignalR connection failed: {ex.GetType().Name}");
        }
    }

    private void CreateListeners()
    {
        _hubConnection.Closed += async error =>
        {
            await Console.Error.WriteLineAsync($"[Gml.Protect] Connection closed: {error?.GetType().Name}");
        };

        _hubConnection.On("RequestLauncherHash",
            async () => { await _hubConnection.SendAsync("ConfirmLauncherHash", "hash"); });

        _hubConnection.On("RefreshProfiles", () =>
        {
            _profilesChanged.OnNext(true);
            return Task.CompletedTask;
        });
    }

    public Task UpdateInfo()
    {
        return _hubConnection.SendAsync("UpdateUserLauncher", _launcherUser.Name);
    }
}
