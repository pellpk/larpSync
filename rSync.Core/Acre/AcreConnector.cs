namespace rSync.Core;

/// <summary>Settings for <see cref="AcreConnector"/>.</summary>
public sealed class AcreSettings
{
    public string ArmaHost { get; set; } = "127.0.0.1";
    public int ArmaPort { get; set; } = 50150;
    public string ArmaKey { get; set; } = "";
}

/// <summary>A snapshot of <see cref="AcreConnector"/>'s state.</summary>
public sealed record AcreStatus(
    LinkState Arma, LinkState TeamSpeak, LinkState Dcs, string Detail,
    string PilotName, string Aircraft, double FrequencyMHz, bool Transmitting, bool Receiving);

/// <summary>
/// The pilot's radio link into ACRE2 through TeamSpeak. NOT BUILT YET (milestone 2): for now it only reports
/// that it is off, so the UI can be wired up against the final shape.
/// </summary>
public sealed class AcreConnector
{
    private readonly AcreSettings _s;
    private AcreStatus _status = new(LinkState.Off, LinkState.Off, LinkState.Off, "Radio comes in milestone 2", "", "", 0, false, false);

    public event Action<AcreStatus>? StatusChanged;
    public event Action<string>? Log;

    public AcreStatus Status => _status;

    public AcreConnector(AcreSettings settings) => _s = settings;

    public Task StartAsync()
    {
        Log?.Invoke($"[{DateTime.Now:HH:mm:ss}] Radio (ACRE) is not built yet - coming in milestone 2");
        StatusChanged?.Invoke(_status);
        return Task.CompletedTask;
    }

    public Task StopAsync() => Task.CompletedTask;

    /// <summary>The frequency the pilot's radio is on (MHz). Stored now, used once the radio exists.</summary>
    public void SetFrequency(double mhz)
    {
        _status = _status with { FrequencyMHz = mhz };
        StatusChanged?.Invoke(_status);
    }
}
