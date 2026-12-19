using System.Runtime.InteropServices;
using System.Windows;
using GlassDesk.Core;
using Microsoft.Win32.SafeHandles;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;

namespace GlassDesk.App.Services;

/// <summary>Ein Akkustand: 0–100 Prozent oder null, wenn das Teil gerade keinen Wert sendet.</summary>
public readonly record struct Battery(int? Percent, bool Charging);

/// <summary>Was die Kopfhörer gerade über Bluetooth LE von sich erzählen.</summary>
public sealed record PodStatus(string Model, Battery Left, Battery Right, Battery Case, bool LidOpen, short Rssi, DateTime Seen)
{
    public bool IsHeadphone => Model.Contains("Max", StringComparison.Ordinal);
}

/// <summary>
/// Erkennt AirPods in der Nähe, sobald das Case geöffnet wird, und zeigt Akkustände an.
/// Nur Zuhören: Kopfhörer von Apple senden ihren Status offen als Bluetooth-LE-Werbung.
/// Verbinden läuft über die normale Windows-Bluetooth-Schnittstelle – keine Treiber, keine Systemänderung.
/// </summary>
public static class AirPodsService
{
    private const ushort AppleCompany = 0x004C;
    private const byte ProximityType = 0x07;
    private const short NearbyRssi = -72;

    private static BluetoothLEAdvertisementWatcher? _watcher;
    private static System.Windows.Threading.DispatcherTimer? _retry;
    private static DateTime _lastStrong = DateTime.MinValue, _lastShown = DateTime.MinValue, _lastLog = DateTime.MinValue;
    private static int _lastLid = -1;

    /// <summary>Neuester Stand der Kopfhörer in Reichweite (oder null).</summary>
    public static PodStatus? Current { get; private set; }

    /// <summary>Wird auf dem UI-Thread ausgelöst, wenn ein Case in der Nähe geöffnet wurde.</summary>
    public static event Action<PodStatus>? CaseOpened;
    /// <summary>Wird auf dem UI-Thread ausgelöst, wenn sich die Werte ändern.</summary>
    public static event Action<PodStatus>? Updated;
    /// <summary>Schließt eine offene Karte, wenn der Deckel wieder zugeht; gibt true zurück, wenn eine offen war.</summary>
    public static Func<bool>? CloseCard;

    public static bool Enabled => App.Settings.Features.AirPodsPopup;

    public static void Start()
    {
        if (_watcher is not null || !Enabled) return;
        try
        {
            _watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
            _watcher.AdvertisementFilter.Advertisement.ManufacturerData.Add(new BluetoothLEManufacturerData { CompanyId = AppleCompany });
            _watcher.Received += OnReceived;
            _watcher.Stopped += (_, e) =>
            {
                // Bluetooth aus oder Adapter weg: später erneut versuchen
                if (e.Error != BluetoothError.Success) Application.Current?.Dispatcher.BeginInvoke(ScheduleRetry);
            };
            _watcher.Start();
            Log.Info("AirPods-Erkennung gestartet");
        }
        catch (Exception ex)
        {
            Log.Error("AirPods-Erkennung", ex);
            _watcher = null;
            ScheduleRetry();
        }
    }

    public static void Stop()
    {
        _retry?.Stop();
        _retry = null;
        if (_watcher is null) return;
        try { _watcher.Received -= OnReceived; _watcher.Stop(); } catch (Exception) { }
        _watcher = null;
    }

    private static void ScheduleRetry()
    {
        Stop();
        if (!Enabled) return;
        _retry = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _retry.Tick += (_, _) => { _retry?.Stop(); _retry = null; Start(); };
        _retry.Start();
    }

    private static void OnReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        if (args.RawSignalStrengthInDBm < NearbyRssi) return; // nur Geräte direkt neben dem PC, nicht die vom Nachbarn
        foreach (var md in args.Advertisement.ManufacturerData)
        {
            if (md.CompanyId != AppleCompany) continue;
            var bytes = new byte[md.Data.Length];
            using (var reader = global::Windows.Storage.Streams.DataReader.FromBuffer(md.Data)) reader.ReadBytes(bytes);
            if (Parse(bytes, args.RawSignalStrengthInDBm) is not { } status) continue;
            int lid = bytes.Length > 8 ? bytes[8] : -1;
            Application.Current?.Dispatcher.BeginInvoke(() => Publish(status, lid));
            return;
        }
    }

    private static void Publish(PodStatus status, int lid)
    {
        if ((status.Seen - _lastLog).TotalMinutes >= 2)
        {
            _lastLog = status.Seen;
            Log.Info($"AirPods in der Nähe: {status.Model}, Signal {status.Rssi} dBm, Deckel {(status.LidOpen ? "offen" : "zu")}");
        }
        bool fresh = (status.Seen - _lastStrong).TotalSeconds > 45;
        bool lidChanged = _lastLid >= 0 && lid != _lastLid;
        _lastStrong = status.Seen;
        _lastLid = lid;
        Current = status;
        Updated?.Invoke(status);
        // „Gerade geöffnet“: der Deckelzähler hat sich geändert und der Deckel ist offen, oder das Case war länger still
        // Deckel bewegt, während die Karte offen ist: das war das Zuklappen
        if (lidChanged && CloseCard?.Invoke() == true) return;
        bool opened = status.LidOpen && (lidChanged || fresh);
        if (opened && (status.Case.Percent is not null || status.IsHeadphone) && (status.Seen - _lastShown).TotalSeconds > 8)
        {
            _lastShown = status.Seen;
            CaseOpened?.Invoke(status);
        }
    }

    /// <summary>
    /// Liest das Apple-Statuspaket (Typ 0x07). Aufbau nach öffentlich beschriebenen Messungen:
    /// [0] Typ, [1] Länge, [3..4] Modell, [5] Zustand, [6] Akku linker/rechter Stöpsel (je 4 Bit, 0–10 = ×10 %, 15 = unbekannt),
    /// [7] oben Ladebits, unten Akku des Case, [8] Deckelzähler.
    /// </summary>
    public static PodStatus? Parse(byte[] d, short rssi)
    {
        if (d.Length < 9 || d[0] != ProximityType || d[1] < 7) return null;
        int model = d[3] << 8 | d[4];
        string? name = ModelName(model);
        if (name is null) return null;

        // Bit 5 im Zustandsbyte sagt, welche Hälfte des Akkubytes zu welchem Ohr gehört
        bool swapped = (d[5] & 0x20) == 0;
        int hi = d[6] >> 4, lo = d[6] & 0x0F;
        int left = swapped ? hi : lo, right = swapped ? lo : hi;
        int charge = d[7] >> 4, box = d[7] & 0x0F;
        bool leftCharging = (charge & (swapped ? 0b010 : 0b001)) != 0;
        bool rightCharging = (charge & (swapped ? 0b001 : 0b010)) != 0;
        bool caseCharging = (charge & 0b100) != 0;

        static int? Level(int v) => v <= 10 ? Math.Min(100, v * 10) : null;
        return new PodStatus(name, new Battery(Level(left), leftCharging), new Battery(Level(right), rightCharging),
            new Battery(Level(box), caseCharging), LidOpen: true, rssi, DateTime.UtcNow);
    }

    private static string? ModelName(int model) => model switch
    {
        0x0220 => "AirPods",
        0x0F20 => "AirPods (2. Generation)",
        0x1320 => "AirPods (3. Generation)",
        0x1920 => "AirPods 4",
        0x1B20 => "AirPods 4",
        0x0E20 => "AirPods Pro",
        0x1420 => "AirPods Pro (2. Generation)",
        0x2420 => "AirPods Pro (2. Generation)",
        0x2720 => "AirPods Pro 3",
        0x0A20 => "AirPods Max",
        0x1F20 => "AirPods Max",
        0x0B20 => "Powerbeats Pro",
        0x1120 => "Beats Studio Buds",
        0x1020 => "Beats Flex",
        0x0620 => "Beats Solo",
        0x0920 => "Beats Studio",
        _ => null,
    };

    // ---------------------------------------------------------------- Gekoppelte Geräte

    /// <summary>Gekoppelte Kopfhörer von Apple/Beats (klassisches Bluetooth), passend zum Modell bevorzugt.</summary>
    public static async Task<BluetoothDevice?> FindPairedAsync(string model)
    {
        try
        {
            var all = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
            var candidates = all.Where(d => d.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase) || d.Name.Contains("Beats", StringComparison.OrdinalIgnoreCase)).ToList();
            var family = model.StartsWith("Beats", StringComparison.Ordinal) || model.StartsWith("Powerbeats", StringComparison.Ordinal) ? "Beats"
                : model.Contains("Max") ? "Max" : model.Contains("Pro") ? "Pro" : "AirPods";
            var pick = candidates.FirstOrDefault(d => d.Name.Contains(family, StringComparison.OrdinalIgnoreCase)) ?? candidates.FirstOrDefault();
            return pick is null ? null : await BluetoothDevice.FromIdAsync(pick.Id);
        }
        catch (Exception ex) { Log.Error("Gekoppelte Kopfhörer suchen", ex); return null; }
    }

    /// <summary>
    /// Verbindet gekoppelte Kopfhörer als Audiogerät. Windows bietet dafür den „Einmal neu verbinden“-Befehl
    /// an den Bluetooth-Audiofiltern (KSPROPERTY_ONESHOT_RECONNECT). Gibt true zurück, wenn Windows den Befehl angenommen hat.
    /// </summary>
    public static async Task<bool> ConnectAsync(BluetoothDevice device)
    {
        string name = device.Name;
        bool sent = false;
        try
        {
            var filters = await DeviceInformation.FindAllAsync(
                "System.Devices.InterfaceClassGuid:=\"{6994AD04-93EF-11D0-A3CC-00A0C9223196}\" AND System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True");
            foreach (var f in filters)
            {
                if (!f.Id.Contains("BTH", StringComparison.OrdinalIgnoreCase)) continue;
                if (!f.Name.Contains(name, StringComparison.OrdinalIgnoreCase) && !name.Contains(f.Name.Split(' ')[0], StringComparison.OrdinalIgnoreCase)) continue;
                if (await Task.Run(() => Reconnect(f.Id))) sent = true;
            }
        }
        catch (Exception ex) { Log.Error("AirPods verbinden", ex); }
        Log.Info(sent ? $"Verbindungsanfrage an {name} gesendet" : $"{name}: kein Bluetooth-Audiofilter gefunden");
        return sent;
    }

    public static bool IsConnected(BluetoothDevice? device) => device?.ConnectionStatus == BluetoothConnectionStatus.Connected;

    // KSPROPSETID_BtAudio aus bthhfpddi.h (Windows Driver Kit, öffentlich dokumentiert)
    private static readonly Guid BtAudioSet = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");
    private const uint IoctlKsProperty = 0x002F0003;
    private const uint KsPropertyTypeGet = 0x1;
    private const uint OneShotReconnect = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct KsProperty { public Guid Set; public uint Id; public uint Flags; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, ref KsProperty input, int inputSize, nint output, int outputSize, out int returned, nint overlapped);

    private static bool Reconnect(string interfacePath)
    {
        using var h = CreateFile(interfacePath, 0x80000000 | 0x40000000, 0x1 | 0x2, 0, 3 /* OPEN_EXISTING */, 0, 0);
        if (h.IsInvalid) return false;
        var p = new KsProperty { Set = BtAudioSet, Id = OneShotReconnect, Flags = KsPropertyTypeGet };
        return DeviceIoControl(h, IoctlKsProperty, ref p, Marshal.SizeOf<KsProperty>(), 0, 0, out _, 0);
    }
}
