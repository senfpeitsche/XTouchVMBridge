using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using XTouchVMBridge.Core.Enums;
using XTouchVMBridge.Core.Hardware;
using XTouchVMBridge.Core.Interfaces;
using XTouchVMBridge.Core.Models;
using XTouchVMBridge.Voicemeeter.Services;

namespace XTouchVMBridge.App.Services;

/// <summary>
/// Runs the Home Assistant master-button actions: toggling entities, dimming a light with the
/// main fader, and keeping the button LEDs in line with the entity states.
/// </summary>
public class HomeAssistantButtonService : BackgroundService
{
    private const int MainFaderChannel = 8;
    private const int DimTimeoutMs = 2000;
    private const int DimSendIntervalMs = 100;
    private static readonly TimeSpan LedPollInterval = TimeSpan.FromSeconds(5);

    private readonly ILogger<HomeAssistantButtonService> _logger;
    private readonly HomeAssistantClient _client;
    private readonly IMidiDevice _midiDevice;
    private readonly VoicemeeterBridge _bridge;
    private readonly XTouchVMBridgeConfig _config;
    private readonly object _dimLock = new();
    private volatile DimSession? _dimSession;

    public HomeAssistantButtonService(
        ILogger<HomeAssistantButtonService> logger,
        HomeAssistantClient client,
        IMidiDevice midiDevice,
        VoicemeeterBridge bridge,
        XTouchVMBridgeConfig config)
    {
        _logger = logger;
        _client = client;
        _midiDevice = midiDevice;
        _bridge = bridge;
        _config = config;
    }

    public async Task ToggleAsync(int noteNumber, string entityId)
    {
        try
        {
            await _client.ToggleAsync(entityId);
            await RefreshLedAsync(noteNumber, entityId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Home Assistant: {Entity} konnte nicht geschaltet werden.", entityId);
        }
    }

    /// <summary>
    /// Turns the light off if it is on. Otherwise turns it on and hands it the main fader
    /// until the fader has not moved for two seconds.
    /// </summary>
    public async Task ToggleDimmableLightAsync(int noteNumber, string entityId)
    {
        DimSession session;
        lock (_dimLock)
        {
            if (_dimSession is { } running && running.NoteNumber == noteNumber)
            {
                running.TurnOffRequested = true;
                return;
            }

            session = new DimSession(noteNumber, entityId);
            _dimSession = session;
            _bridge.BeginMainFaderOverride(position =>
            {
                session.TargetPercent = FaderControl.PositionToPercent(position);
                session.Touch();
            });
        }

        try
        {
            await StartSessionAsync(session);

            // Sends only the latest value per interval, so a fast fader move does not flood the light.
            int sentPercent = -1;
            bool turnedOff = false;
            while (IsActive(session) ||
                   (session.TurnOffRequested ? !turnedOff : session.TargetPercent != sentPercent))
            {
                if (session.TurnOffRequested)
                {
                    // Brightness is no longer sent from here on, it would turn the light on again.
                    if (!turnedOff)
                    {
                        turnedOff = true;
                        await _client.TurnOffAsync(entityId);
                    }
                }
                else if (session.TargetPercent != sentPercent)
                {
                    sentPercent = session.TargetPercent;
                    await SetBrightnessAsync(session, sentPercent);
                }

                await Task.Delay(DimSendIntervalMs);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler im Dimm-Modus für {Entity}.", entityId);
        }
        finally
        {
            lock (_dimLock)
            {
                if (_dimSession == session)
                {
                    _dimSession = null;
                    _bridge.EndMainFaderOverride();
                }
            }
        }

        _logger.LogInformation("Dimm-Modus beendet: {Entity}", entityId);
        try
        {
            _midiDevice.SetMasterButtonLed(noteNumber, LedState.Off);
            await RefreshLedAsync(noteNumber, entityId);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Home Assistant: LED für Note {Note} nicht aktualisiert.", noteNumber);
        }
    }

    // While the fader is held the mode stays on: giving it back to the volume under the
    // user's finger would make the volume jump to the brightness position.
    private bool IsActive(DimSession session) =>
        _dimSession == session &&
        _midiDevice.IsConnected &&
        (_midiDevice.IsMainFaderTouched ||
         (!session.StopRequested && !session.TurnOffRequested && session.IdleMs < DimTimeoutMs));

    private async Task StartSessionAsync(DimSession session)
    {
        try
        {
            var light = await _client.GetEntityAsync(session.EntityId)
                ?? throw new InvalidOperationException($"Entität {session.EntityId} nicht gefunden.");

            if (light.IsOn)
            {
                session.TurnOffRequested = true;
                return;
            }

            _midiDevice.SetMasterButtonLed(session.NoteNumber, LedState.Blink);
            _logger.LogInformation("Dimm-Modus gestartet: {Entity}", session.EntityId);
            await _client.TurnOnAsync(session.EntityId);

            // Some lights report their brightness only a moment after switching on.
            for (int i = 0; i < 10 && light.BrightnessPercent == 0; i++)
            {
                if (i > 0)
                    await Task.Delay(100);
                light = await _client.GetEntityAsync(session.EntityId) ?? light;
            }

            if (_dimSession == session && !_midiDevice.IsMainFaderTouched && session.TargetPercent < 0)
                _midiDevice.SetFader(MainFaderChannel, FaderControl.PercentToPosition(light.BrightnessPercent));
            session.Touch();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Home Assistant: {Entity} konnte nicht eingeschaltet werden.", session.EntityId);
            session.StopRequested = true;
        }
    }

    private async Task SetBrightnessAsync(DimSession session, int percent)
    {
        try
        {
            await _client.SetBrightnessAsync(session.EntityId, percent);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Home Assistant: Helligkeit von {Entity} nicht gesetzt.", session.EntityId);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        bool lastPollFailed = false;
        using var timer = new PeriodicTimer(LedPollInterval);
        try
        {
            do
            {
                try
                {
                    if (_client.IsConfigured && _midiDevice.IsConnected)
                        await RefreshAllLedsAsync();
                    lastPollFailed = false;
                }
                catch (Exception ex)
                {
                    // Logged once per outage, not every five seconds.
                    if (!lastPollFailed)
                        _logger.LogWarning(ex, "Home Assistant: Status-Abfrage fehlgeschlagen.");
                    lastPollFailed = true;
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // App is shutting down.
        }
    }

    private async Task RefreshAllLedsAsync()
    {
        foreach (var (noteNumber, action) in _config.MasterButtonActions.ToArray())
        {
            if (action.IsHomeAssistantAction && !string.IsNullOrWhiteSpace(action.HomeAssistantEntityId))
                await RefreshLedAsync(noteNumber, action.HomeAssistantEntityId);
        }
    }

    private async Task RefreshLedAsync(int noteNumber, string entityId)
    {
        var entity = await _client.GetEntityAsync(entityId);

        // The mapping or the dim mode may have changed while the request was running.
        if (_dimSession?.NoteNumber == noteNumber ||
            !_config.MasterButtonActions.TryGetValue(noteNumber, out var action) ||
            !action.IsHomeAssistantAction ||
            action.HomeAssistantEntityId != entityId)
            return;

        _midiDevice.SetMasterButtonLed(noteNumber, entity?.IsOn == true ? LedState.On : LedState.Off);
    }

    private sealed class DimSession
    {
        private long _lastChange = Environment.TickCount64;

        public DimSession(int noteNumber, string entityId)
        {
            NoteNumber = noteNumber;
            EntityId = entityId;
        }

        public int NoteNumber { get; }
        public string EntityId { get; }
        public volatile int TargetPercent = -1; // -1 = fader not moved yet
        public volatile bool StopRequested;
        public volatile bool TurnOffRequested;
        public long IdleMs => Environment.TickCount64 - Interlocked.Read(ref _lastChange);
        public void Touch() => Interlocked.Exchange(ref _lastChange, Environment.TickCount64);
    }
}
