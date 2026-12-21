using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using XTouchVMBridge.Core.Events;
using XTouchVMBridge.Core.Hardware;
using XTouchVMBridge.Core.Interfaces;
using XTouchVMBridge.Core.Models;
using XTouchVMBridge.Voicemeeter.Services;

namespace XTouchVMBridge.Tests.Services;

public class MainFaderOverrideTests
{
    private const double VolumeDb = -10.0;

    [Fact]
    public async Task Override_KeepsVolumeUntouched_AndEndMovesFaderBackToVolume()
    {
        var midi = Fake.Create<IMidiDevice>();
        midi.Returns["get_IsMainFaderTouched"] = true;
        midi.Returns["get_Channels"] = new List<XTouchChannel>();
        var vm = Fake.Create<IVoicemeeterService>();
        vm.Returns["GetParameter"] = (float)VolumeDb;
        var config = new XTouchVMBridgeConfig
        {
            ChannelViews = { new ChannelViewConfig { Name = "Home", Channels = new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, MainFaderChannel = 12 } }
        };

        using var bridge = new VoicemeeterBridge(
            NullLogger<VoicemeeterBridge>.Instance,
            (IMidiDevice)(object)midi,
            (IVoicemeeterService)(object)vm,
            Options.Create(config),
            (IConfigurationService)(object)Fake.Create<IConfigurationService>());
        await bridge.StartAsync(CancellationToken.None);
        Assert.True(SpinWait.SpinUntil(() => midi.Handlers.ContainsKey("ConnectionStateChanged"), 5000));

        int? moved = null;
        bridge.BeginMainFaderOverride(position => moved = position);
        midi.Raise("FaderTouched", new FaderTouchEventArgs(8, true));
        midi.Raise("FaderChanged", new FaderEventArgs(8, 1234, 0));
        midi.Raise("FaderTouched", new FaderTouchEventArgs(8, false));

        Assert.Equal(1234, moved);
        Assert.DoesNotContain(vm.Calls, call => call.Name is "SetGain" or "SetParameter");
        Assert.DoesNotContain(midi.Calls, call => call.Name == "SetFaderDb");

        bridge.EndMainFaderOverride();
        var restore = Assert.Single(midi.Calls, call => call.Name == "SetFaderDb");
        Assert.Equal(new object?[] { 8, VolumeDb }, restore.Args);

        midi.Raise("FaderChanged", new FaderEventArgs(8, FaderControl.DbToPosition(-20), -20));
        Assert.Contains(vm.Calls, call => call.Name == "SetGain");
        Assert.Equal(1234, moved);

        await bridge.StopAsync(CancellationToken.None);
    }

    /// <summary>Records calls and event handlers of any interface.</summary>
    public class Fake : DispatchProxy
    {
        public Dictionary<string, object?> Returns { get; } = new();
        public System.Collections.Concurrent.ConcurrentQueue<(string Name, object?[] Args)> Calls { get; } = new();
        public System.Collections.Concurrent.ConcurrentDictionary<string, Delegate> Handlers { get; } = new();

        public static Fake Create<T>() where T : class => (Fake)(object)Create<T, Fake>();

        public void Raise(string eventName, EventArgs args) => Handlers[eventName].DynamicInvoke(this, args);

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name.StartsWith("add_"))
            {
                Handlers[method.Name[4..]] = (Delegate)args![0]!;
                return null;
            }

            Calls.Enqueue((method.Name, args ?? Array.Empty<object?>()));
            if (Returns.TryGetValue(method.Name, out var value))
                return value;
            return method.ReturnType.IsValueType && method.ReturnType != typeof(void)
                ? Activator.CreateInstance(method.ReturnType)
                : null;
        }
    }
}
