using System.Runtime.CompilerServices;
using BetterIW4ToDiscord.Configuration;
using BetterIW4ToDiscord.WebHook.Components;
using BetterIW4ToDiscord.WebHook.Hooks;
using Microsoft.Extensions.DependencyInjection;
using SharedLibraryCore;
using SharedLibraryCore.Configuration;
using SharedLibraryCore.Events.Game;
using SharedLibraryCore.Events.Management;
using SharedLibraryCore.Events.Server;
using SharedLibraryCore.Interfaces;
using SharedLibraryCore.Interfaces.Events;

namespace BetterIW4ToDiscord;

public class Plugin : IPluginV2
{
    private readonly WebHookDispatcher _webHookDispatcher;
    private readonly WebHookManager _webhookManager;
    private readonly ConfigurationRoot _config;
    private readonly Resources _resources;
    public string Name => "Better IW4 To Discord";
    public string Author => "Amos";
    public string Version => "2026-12-31";

    public Plugin(WebHookDispatcher webHookDispatcher, WebHookManager webhookManager, ConfigurationRoot config, Resources resources)
    {
        _webHookDispatcher = webHookDispatcher;
        _webhookManager = webhookManager;
        _config = config;
        _resources = resources;

        foreach (var property in config.WebHooks.GetType().GetProperties())
        {
            if (property.PropertyType != typeof(string)) continue;
            var value = property.GetValue(config.WebHooks) as string;
            if (!string.IsNullOrEmpty(value)) continue;
            Console.WriteLine($"[{Name}] Unloaded. Configuration property {property.Name} is empty.");
            return;
        }

        IManagementEventSubscriptions.ClientPenaltyAdministered += OnClientPenaltyAdministered;
        IManagementEventSubscriptions.ClientPenaltyRevoked += OnClientPenaltyRevoked;
        IManagementEventSubscriptions.ClientStateAuthorized += OnClientStateAuthorized;
        IManagementEventSubscriptions.ClientStateDisposed += OnClientStateDisposed;

        IGameServerEventSubscriptions.ConnectionInterrupted += OnConnectionInterrupted;
        IGameServerEventSubscriptions.ConnectionRestored += OnConnectionRestored;
        IGameServerEventSubscriptions.MonitoringStarted += OnMonitoringStarted;
        IGameServerEventSubscriptions.ServerRemoved += OnServerRemoved;

        IGameEventSubscriptions.ClientMessaged += OnClientMessaged;

        IManagementEventSubscriptions.Load += OnLoad;

        // IW4MAdmin 2026.11.23.2 and older do not have it
        if (typeof(IManagementEventSubscriptions).GetEvent("ClientMoved") is not null) SubscribeToMoves();
    }

    // On its own, as a method that names an event IW4MAdmin does not have cannot run at all
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void SubscribeToMoves() => IManagementEventSubscriptions.ClientMoved += OnClientMoved;

    public static void RegisterDependencies(IServiceCollection serviceCollection)
    {
        serviceCollection.AddSingleton<WebHookDispatcher>();
        serviceCollection.AddSingleton<WebHookManager>();
        serviceCollection.AddSingleton<Resources>();
        serviceCollection.AddConfiguration("BetterIW4ToDiscord", new ConfigurationRoot());
    }

    private Task OnLoad(IManager manager, CancellationToken token)
    {
        Console.WriteLine($"[{Name}] loaded. Version: {Version}");
        return Task.CompletedTask;
    }

    private async Task OnClientMessaged(ClientMessageEvent messageEvent, CancellationToken token)
    {
        var map = _resources.GetParser(messageEvent.Server.RconParser.Name);

        var message = new ClientMessageHook
        {
            Title = messageEvent.Client.CleanedName,
            Footer = new Footer
            {
                Text = messageEvent.Server.ServerName.StripColors()
            },
            Description = messageEvent.Message.StripColors(),
            DateTimeOffset = DateTimeOffset.Now,
            Colour = 3564200,
            Author = new Author
            {
                Name = map.Name,
                IconUri = map.IconUri
            }
        };

        await _webHookDispatcher.SendWebHookAsync(_config.WebHooks.ClientMessage, message, token);
    }

    private async Task OnMonitoringStarted(MonitorStartEvent startEvent, CancellationToken token) =>
        await _webhookManager.BuildServerStatusEmbedAsync(startEvent.Server, "Monitoring started on", 3394699, token);

    // Not MonitoringStopped, which is also raised for every server when IW4MAdmin stops
    private async Task OnServerRemoved(ServerRemoveEvent removeEvent, CancellationToken token) =>
        await _webhookManager.BuildServerStatusEmbedAsync(removeEvent.Server, "Monitoring stopped on", 10029348, token);

    private async Task OnConnectionRestored(ConnectionRestoreEvent restoreEvent, CancellationToken token) =>
        await _webhookManager.BuildServerStatusEmbedAsync(restoreEvent.Server, "Restored started to", 3394611, token);

    private async Task OnConnectionInterrupted(ConnectionInterruptEvent interruptEvent, CancellationToken token) =>
        await _webhookManager.BuildServerStatusEmbedAsync(interruptEvent.Server, "Lost connection to", 15073280, token);

    private async Task OnClientStateDisposed(ClientStateDisposeEvent disposeEvent, CancellationToken token) =>
        await _webhookManager.BuildClientConnectionEmbedAsync(disposeEvent.Client, "Disconnected", 10029348, token);

    private async Task OnClientStateAuthorized(ClientStateAuthorizeEvent authorizeEvent, CancellationToken token) =>
        await _webhookManager.BuildClientConnectionEmbedAsync(authorizeEvent.Client, "Connected", 96820, token);

    // Neither a disconnect nor a connect. Without a previous client they stay on the same server for IW4MAdmin, and those
    // who were not authorized before the move are still to be announced as connected
    private Task OnClientMoved(ClientMoveEvent moveEvent, CancellationToken token) =>
        moveEvent.Move.PreviousClient is { IsAuthorized: true } previous
            ? _webhookManager.BuildClientConnectionEmbedAsync(moveEvent.Client,
                $"Moved from **{previous.CurrentServer.ServerName.StripColors()}**", 3394699, token)
            : Task.CompletedTask;

    private async Task OnClientPenaltyRevoked(ClientPenaltyRevokeEvent revokeEvent, CancellationToken token) =>
        await _webhookManager.OnClientPenaltyAsync(revokeEvent.Client, revokeEvent.Penalty, token);

    private async Task OnClientPenaltyAdministered(ClientPenaltyEvent penaltyEvent, CancellationToken token) =>
        await _webhookManager.OnClientPenaltyAsync(penaltyEvent.Client, penaltyEvent.Penalty, token);
}
