// Adapted from DCS-SimpleRadio Standalone's InputDeviceManager (Ciribob and contributors, GPL-3.0):
// https://github.com/ciribob/DCS-SimpleRadioStandalone/blob/master/DCS-SR-Client/Singletons/InputDeviceManager.cs
// Same approach: DirectInput in background mode, so binds work while DCS has focus. Keyboard and
// joysticks/HOTAS only (no mouse, no XInput), one plain button per bind (no modifiers).

using SharpDX.DirectInput;

namespace larpSync.Core.Input;

/// <summary>One bound button: a key, a joystick/HOTAS button, or a hat direction.</summary>
/// <param name="Device">The device's DirectInput instance id (stays the same for that device on this PC).</param>
/// <param name="DeviceName">e.g. "Keyboard", "Joystick - HOTAS Warthog".</param>
/// <param name="Button">Key index, button index (0-127), or 128+ for a hat (POV).</param>
/// <param name="Value">For a hat: the direction in hundredths of a degree (0 up, 9000 right...).</param>
/// <param name="Text">What to show the user, e.g. "Space" or "Button 3".</param>
public sealed record InputBind(Guid Device, string DeviceName, int Button, int Value, string Text)
{
    public override string ToString() => $"{DeviceName}: {Text}";
}

/// <summary>
/// Reads the keyboard and every joystick/HOTAS through DirectInput, even while another program (DCS) has
/// focus. Use <see cref="CaptureAsync"/> to bind a button, <see cref="SetBind"/> to watch it, and
/// <see cref="BindChanged"/> to hear when it goes down/up. Events come on a background thread.
/// </summary>
public sealed class InputManager : IDisposable
{
    // devices that pretend to be joysticks, and joysticks that report the wrong type (lists from SRS)
    private static readonly HashSet<Guid> Blacklist = new()
    {
        new("1b171b1c-0000-0000-0000-504944564944"), // Corsair K65 keyboard
        new("1b091b1c-0000-0000-0000-504944564944"), // Corsair K70R keyboard
        new("1b1e1b1c-0000-0000-0000-504944564944"), // Corsair Scimitar mouse
        new("16a40951-0000-0000-0000-504944564944"), // HyperX 7.1 audio
        new("b660044f-0000-0000-0000-504944564944"), // T500 RS gear shift
        new("00f2068e-0000-0000-0000-504944564944"), // CH Pro Pedals
    };
    private static readonly HashSet<Guid> Whitelist = new()
    {
        new("1105231d-0000-0000-0000-504944564944"), // GTX throttle
        new("b351044f-0000-0000-0000-504944564944"), new("b352044f-0000-0000-0000-504944564944"), // F-16 MFDs
        new("b353044f-0000-0000-0000-504944564944"), new("b354044f-0000-0000-0000-504944564944"),
        new("b355044f-0000-0000-0000-504944564944"), new("b356044f-0000-0000-0000-504944564944"),
        new("b357044f-0000-0000-0000-504944564944"), new("b358044f-0000-0000-0000-504944564944"),
        new("11401dd2-0000-0000-0000-504944564944"), // Leo Bodnar button box
        new("204803eb-0000-0000-0000-504944564944"), // VPC throttle
        new("204303eb-0000-0000-0000-504944564944"), // VPC stick
        new("205403eb-0000-0000-0000-504944564944"), new("205603eb-0000-0000-0000-504944564944"),
        new("205503eb-0000-0000-0000-504944564944"), // VPC throttles
        new("82c43344-0000-0000-0000-504944564944"), // VPC rotor TCS
        new("c2ab046d-0000-0000-0000-504944564944"), // Logitech G13
        new("aaaa3344-0000-0000-0000-504944564944"), // K51 (VPC board)
    };

    private readonly DirectInput _di = new();
    private readonly IntPtr _window;
    private readonly object _lock = new();
    private readonly List<(Device Dev, string Name)> _devices = new();
    private readonly Dictionary<int, InputBind?> _binds = new();
    private readonly Dictionary<int, bool> _down = new();
    private Thread? _thread;
    private volatile bool _run;
    private volatile bool _capturing;

    /// <summary>A bound button went down (true) or up (false). The int is the slot you gave <see cref="SetBind"/>.</summary>
    public event Action<int, bool>? BindChanged;

    /// <summary>Names of the devices found (keyboard first).</summary>
    public IReadOnlyList<string> Devices { get { lock (_lock) return _devices.Select(d => d.Name).ToList(); } }

    /// <param name="windowHandle">Your main window's handle (WPF: new WindowInteropHelper(window).Handle).</param>
    public InputManager(IntPtr windowHandle)
    {
        _window = windowHandle;
        FindDevices();
    }

    /// <summary>Looks for devices again (call after plugging a HOTAS in).</summary>
    public void FindDevices()
    {
        lock (_lock)
        {
            foreach (var (d, _) in _devices) Release(d);
            _devices.Clear();
            foreach (var inst in _di.GetDevices())
            {
                if (Blacklist.Contains(inst.ProductGuid)) continue;
                if (_devices.Any(d => d.Dev.Information.InstanceGuid == inst.InstanceGuid)) continue;
                string product = inst.ProductName.Trim().Replace("\0", "");
                try
                {
                    Device? dev = null;
                    if (inst.Type == DeviceType.Keyboard) dev = new Keyboard(_di);
                    else if ((inst.Type >= DeviceType.Joystick && inst.Type <= DeviceType.FirstPerson)
                             || Whitelist.Contains(inst.ProductGuid))
                        dev = new Joystick(_di, inst.InstanceGuid);
                    if (dev == null) continue;
                    dev.SetCooperativeLevel(_window, CooperativeLevel.Background | CooperativeLevel.NonExclusive);
                    dev.Acquire();
                    _devices.Add((dev, dev is Keyboard ? "Keyboard" : product));
                }
                catch { }
            }
        }
    }

    /// <summary>Watches a button for a slot (e.g. 1 = radio 1 PTT). null stops watching it.</summary>
    public void SetBind(int slot, InputBind? bind)
    {
        lock (_lock)
        {
            _binds[slot] = bind;
            if (_down.TryGetValue(slot, out var was) && was) { _down[slot] = false; BindChanged?.Invoke(slot, false); }
        }
        if (_thread == null) StartPolling();
    }

    /// <summary>
    /// Waits for the next key or button press on any device and returns it (like SRS's "Set"). Bound slots
    /// don't fire while this runs. Cancel the token to give up (returns null).
    /// </summary>
    public async Task<InputBind?> CaptureAsync(CancellationToken ct = default)
    {
        _capturing = true;
        try
        {
            var start = Snapshot();
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(50, CancellationToken.None);
                var now = Snapshot();
                foreach (var (key, state) in now)
                {
                    start.TryGetValue(key, out var before);
                    if (state.Value == before.Value) continue;
                    if (key.Button < 128 && state.Value == 0) { start[key] = state; continue; } // a release, not a press
                    if (key.Button >= 128 && state.Value < 0) { start[key] = state; continue; } // hat back to centre
                    return new InputBind(key.Device, state.DeviceName, key.Button, key.Button >= 128 ? state.Value : 1,
                        state.Text);
                }
            }
            return null;
        }
        finally { _capturing = false; }
    }

    // every button/key/hat on every device: (device, button) -> (value, device name, text)
    private Dictionary<(Guid Device, int Button), (int Value, string DeviceName, string Text)> Snapshot()
    {
        var all = new Dictionary<(Guid, int), (int, string, string)>();
        lock (_lock)
        {
            foreach (var (dev, name) in _devices)
            {
                if (dev.IsDisposed) continue;
                var id = dev.Information.InstanceGuid;
                try
                {
                    if (dev is Keyboard kb)
                    {
                        var s = kb.GetCurrentState();
                        for (int j = 0; j < 128 && j < s.AllKeys.Count; j++)
                            all[(id, j)] = (s.IsPressed(s.AllKeys[j]) ? 1 : 0, name, s.AllKeys[j].ToString());
                    }
                    else if (dev is Joystick js)
                    {
                        var s = js.GetCurrentState();
                        for (int j = 0; j < s.Buttons.Length && j < 128; j++)
                            all[(id, j)] = (s.Buttons[j] ? 1 : 0, name, $"Button {j + 1}");
                        var pov = s.PointOfViewControllers;
                        for (int j = 0; j < pov.Length && j < 4; j++)
                            all[(id, 128 + j)] = (pov[j], name, $"Hat {j + 1} {HatDir(pov[j])}");
                    }
                }
                catch { }
            }
        }
        return all;
    }

    private static string HatDir(int v) => v < 0 ? "" : ((v + 2250) / 4500 % 8) switch
    {
        0 => "Up", 1 => "Up-Right", 2 => "Right", 3 => "Down-Right",
        4 => "Down", 5 => "Down-Left", 6 => "Left", _ => "Up-Left",
    };

    private void StartPolling()
    {
        _run = true;
        _thread = new Thread(() =>
        {
            while (_run)
            {
                if (!_capturing)
                {
                    List<(int Slot, InputBind Bind)> binds;
                    lock (_lock) binds = _binds.Where(b => b.Value != null).Select(b => (b.Key, b.Value!)).ToList();
                    foreach (var (slot, bind) in binds)
                    {
                        bool down = IsDown(bind);
                        bool was;
                        lock (_lock) { _down.TryGetValue(slot, out was); _down[slot] = down; }
                        if (down != was) BindChanged?.Invoke(slot, down);
                    }
                }
                Thread.Sleep(20);
            }
        }) { IsBackground = true, Name = "larpSync input" };
        _thread.Start();
    }

    private bool IsDown(InputBind bind)
    {
        lock (_lock)
        {
            foreach (var (dev, _) in _devices)
            {
                if (dev.IsDisposed || dev.Information.InstanceGuid != bind.Device) continue;
                try
                {
                    if (dev is Keyboard kb)
                    {
                        var s = kb.GetCurrentState();
                        return bind.Button < s.AllKeys.Count && s.IsPressed(s.AllKeys[bind.Button]);
                    }
                    if (dev is Joystick js)
                    {
                        var s = js.GetCurrentState();
                        if (bind.Button >= 128)
                        {
                            var pov = s.PointOfViewControllers;
                            return bind.Button - 128 < pov.Length && pov[bind.Button - 128] == bind.Value;
                        }
                        return bind.Button < s.Buttons.Length && s.Buttons[bind.Button];
                    }
                }
                catch { }
            }
        }
        return false;
    }

    private static void Release(Device d)
    {
        try { d.Unacquire(); d.Dispose(); } catch { }
    }

    public void Dispose()
    {
        _run = false;
        _thread?.Join(200);
        lock (_lock)
        {
            foreach (var (d, _) in _devices) Release(d);
            _devices.Clear();
        }
        _di.Dispose();
    }
}
