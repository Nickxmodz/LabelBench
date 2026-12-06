using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Channels;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Devices.Enumeration;
using Windows.Networking.Sockets;

namespace LabelBench;

/// <summary>A printer found nearby. Id is "ble:&lt;address hex&gt;" (Bluetooth LE) or "bt:&lt;Windows device id&gt;" (classic Bluetooth).</summary>
public sealed record FoundPrinter(string Id, string Name, bool Paired = true)
{
    public bool IsBle => Id.StartsWith("ble:");
    public override string ToString() => $"{Name} ({(IsBle ? "Bluetooth LE" : Paired ? "Bluetooth" : "Bluetooth, not paired")})";
}

/// <summary>A connection to a printer: raw bytes out, 32-byte status blocks and other replies in.</summary>
public abstract class PrinterLink : IAsyncDisposable
{
    public readonly Channel<PrinterStatus> Statuses = Channel.CreateUnbounded<PrinterStatus>();
    public readonly Channel<byte[]> Replies = Channel.CreateUnbounded<byte[]>();   // anything that isn't a status block
    public abstract string Name { get; }
    public abstract Task WriteAsync(byte[] data, CancellationToken ct);
    public abstract ValueTask DisposeAsync();

    public static Task<PrinterLink> OpenAsync(string id, Action<string> log, CancellationToken ct) =>
        id.StartsWith("ble:") ? BleLink.ConnectAsync(Convert.ToUInt64(id[4..], 16), log, ct)
        : id.StartsWith("bt:") ? RfcommLink.ConnectAsync(id[3..], log, ct)
        : throw new InvalidOperationException($"Unknown printer id {id}");
}

/// <summary>
/// Bluetooth LE printers (PT-N25BT, PT-P320BT): Brother's BLE service a76eb9e0-…
///   e3  write-without-response + notify: data to the printer, framed as [06 F0 nWrites 00] + payload;
///       the printer acks each packet on e3 with 06 F0 01 (ok) / 06 F0 02 (error).
///   e4  notify: 32-byte status blocks from the printer.
///   e1/e2  encrypted read/write path; not used (Windows can't use it with these printers).
/// The printer must NOT be paired in Windows: a Windows bond makes the GATT service unreachable.
/// </summary>
public sealed class BleLink : PrinterLink
{
    public static readonly Guid ServiceId = new("a76eb9e0-f3ac-4990-84cf-3a94d2426b2b");
    static Guid Char(int n) => new($"a76eb9e{n}-f3ac-4990-84cf-3a94d2426b2b");

    readonly BluetoothLEDevice _device;
    readonly GattDeviceService _service;
    readonly GattCharacteristic _data, _status;
    readonly int _writeSize;
    readonly Channel<byte[]> _acks = Channel.CreateUnbounded<byte[]>();

    public override string Name => _device.Name;

    BleLink(BluetoothLEDevice device, GattDeviceService service, GattCharacteristic data, GattCharacteristic status, int writeSize)
    {
        _device = device; _service = service; _data = data; _status = status; _writeSize = writeSize;
        _data.ValueChanged += (_, e) =>
        {
            var b = e.CharacteristicValue.ToArray();
            if (b is [0x06, 0xF0, _]) _acks.Writer.TryWrite(b); else Replies.Writer.TryWrite(b);
        };
        _status.ValueChanged += (_, e) =>
        {
            var b = e.CharacteristicValue.ToArray();
            if (PrinterStatus.IsStatus(b)) Statuses.Writer.TryWrite(new PrinterStatus(b));
            else Replies.Writer.TryWrite(b);
        };
    }

    /// <summary>Scans for printers advertising Brother's BLE service.</summary>
    public static async Task<List<FoundPrinter>> ScanAsync(TimeSpan time, bool firstOnly, CancellationToken ct = default)
    {
        var found = new Dictionary<ulong, string>();
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.AdvertisementFilter.Advertisement.ServiceUuids.Add(ServiceId);
        watcher.Received += (_, e) =>
        {
            lock (found)
            {
                // The name arrives in the scan response; keep the longest seen.
                if (!found.TryGetValue(e.BluetoothAddress, out var n) || n.Length < e.Advertisement.LocalName.Length)
                    found[e.BluetoothAddress] = e.Advertisement.LocalName;
            }
            if (e.Advertisement.LocalName.Length > 0) first.TrySetResult();
        };
        watcher.Start();
        try
        {
            if (firstOnly) await Task.WhenAny(first.Task, Task.Delay(time, ct)); else await Task.Delay(time, ct);
        }
        finally { watcher.Stop(); }
        lock (found) return found.Select(f => new FoundPrinter($"ble:{f.Key:X12}", f.Value.Length > 0 ? f.Value : "P-touch (Bluetooth LE)")).ToList();
    }

    public static async Task<PrinterLink> ConnectAsync(ulong address, Action<string> log, CancellationToken ct)
    {
        // A Windows pairing breaks GATT access to this printer, so remove it if present.
        using (var probe = await BluetoothLEDevice.FromBluetoothAddressAsync(address))
        {
            if (probe?.DeviceInformation.Pairing.IsPaired == true)
            {
                log("Removing Windows pairing (it blocks printing)...");
                await probe.DeviceInformation.Pairing.UnpairAsync();
                await Task.Delay(3000, ct);
            }
        }

        for (int attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var device = await BluetoothLEDevice.FromBluetoothAddressAsync(address)
                         ?? throw new InvalidOperationException("Printer not found. Is it switched on?");
            try
            {
                var services = await WithTimeout(device.GetGattServicesForUuidAsync(ServiceId, BluetoothCacheMode.Uncached).AsTask(), 8000);
                if (services is { Status: GattCommunicationStatus.Success, Services.Count: > 0 })
                {
                    var service = services.Services[0];
                    var chars = await service.GetCharacteristicsAsync(BluetoothCacheMode.Cached);
                    if (chars.Characteristics.Count == 0) chars = await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
                    var map = chars.Characteristics.ToDictionary(c => c.Uuid);
                    if (map.TryGetValue(Char(3), out var data) && map.TryGetValue(Char(4), out var status))
                    {
                        var session = await GattSession.FromDeviceIdAsync(device.BluetoothDeviceId);
                        int writeSize = Math.Min((int)session.MaxPduSize, 517) - 5;   // same as Brother's app: MTU - 5
                        var link = new BleLink(device, service, data, status, writeSize);
                        await data.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify);
                        await status.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify);
                        log($"Connected to {device.Name}");
                        return link;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log($"Connect attempt {attempt}: {ex.Message}"); }
            device.Dispose();
            if (attempt >= 5) throw new InvalidOperationException("Could not connect to the printer. Turn it off and on, then try again.");
            log($"Printer not answering, retrying ({attempt}/5)...");
            await Task.Delay(2000, ct);
        }
    }

    static async Task<T?> WithTimeout<T>(Task<T> task, int ms) where T : class =>
        await Task.WhenAny(task, Task.Delay(ms)) == task ? await task : null;

    /// <summary>Sends bytes using Brother's framed write-without-response protocol, waiting for the printer's ack per packet.</summary>
    public override async Task WriteAsync(byte[] data, CancellationToken ct)
    {
        int packetPayload = _writeSize * 8 - 4;
        for (int off = 0; off < data.Length; off += packetPayload)
        {
            var payload = data.AsSpan(off, Math.Min(packetPayload, data.Length - off));
            int writes = (payload.Length + 4 + _writeSize - 1) / _writeSize;
            var packet = new byte[payload.Length + 4];
            packet[0] = 0x06; packet[1] = 0xF0; packet[2] = (byte)writes; packet[3] = 0x00;
            payload.CopyTo(packet.AsSpan(4));

            while (_acks.Reader.TryRead(out _)) { }
            for (int i = 0; i < packet.Length; i += _writeSize)
            {
                var chunk = packet[i..Math.Min(i + _writeSize, packet.Length)];
                var r = await _data.WriteValueWithResultAsync(chunk.AsBuffer(), GattWriteOption.WriteWithoutResponse);
                if (r.Status != GattCommunicationStatus.Success) throw new IOException($"Bluetooth write failed: {r.Status}");
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(data.Length > 1024 ? 10000 : 3000);
            byte[] ack;
            try { ack = await _acks.Reader.ReadAsync(timeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("Printer did not acknowledge data"); }
            if (ack is not [0x06, 0xF0, 0x01]) throw new IOException($"Printer rejected data ({BitConverter.ToString(ack)})");
        }
    }

    public override ValueTask DisposeAsync()
    {
        _service.Dispose();
        _device.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Classic Bluetooth printers (PT-P300BT, PT-P710BT, PT-P910BT, PT-E/D…BT): a serial port (RFCOMM SPP) carrying
/// Brother's raster commands unframed, with 32-byte status blocks coming back. These printers must be paired.
/// </summary>
public sealed class RfcommLink : PrinterLink
{
    readonly BluetoothDevice _device;
    readonly StreamSocket _socket;
    readonly Stream _out;
    readonly CancellationTokenSource _stop = new();
    readonly Task _reader;

    public override string Name => _device.Name;

    RfcommLink(BluetoothDevice device, StreamSocket socket)
    {
        _device = device; _socket = socket;
        _out = socket.OutputStream.AsStreamForWrite(0);
        _reader = Task.Run(ReadLoop);
    }

    static bool IsPrinterName(string name) => name.StartsWith("PT-", StringComparison.OrdinalIgnoreCase);

    /// <summary>Paired classic Bluetooth P-touch printers.</summary>
    public static async Task<List<FoundPrinter>> PairedAsync()
    {
        var devices = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
        return devices.Where(d => IsPrinterName(d.Name)).Select(d => new FoundPrinter($"bt:{d.Id}", d.Name)).ToList();
    }

    /// <summary>Searches for unpaired classic Bluetooth P-touch printers (they must be on and discoverable).</summary>
    public static async Task<List<FoundPrinter>> DiscoverAsync(TimeSpan time, CancellationToken ct = default)
    {
        var found = new Dictionary<string, string>();
        var watcher = DeviceInformation.CreateWatcher(BluetoothDevice.GetDeviceSelectorFromPairingState(false));
        watcher.Added += (_, d) => { if (IsPrinterName(d.Name)) lock (found) found[d.Id] = d.Name; };
        watcher.Updated += (_, _) => { };
        watcher.Start();
        try { await Task.Delay(time, ct); }
        finally { if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) watcher.Stop(); }
        lock (found) return found.Select(f => new FoundPrinter($"bt:{f.Key}", f.Value, Paired: false)).ToList();
    }

    /// <summary>Pairs with a printer, answering the usual P-touch prompts (confirm, or PIN 0000).</summary>
    public static async Task PairAsync(string deviceId, Action<string> log)
    {
        var info = await DeviceInformation.CreateFromIdAsync(deviceId);
        if (info.Pairing.IsPaired) return;
        log($"Pairing with {info.Name}...");
        var custom = info.Pairing.Custom;
        custom.PairingRequested += (_, e) =>
        {
            switch (e.PairingKind)
            {
                case DevicePairingKinds.ProvidePin: e.Accept("0000"); break;
                default: e.Accept(); break;
            }
        };
        var kinds = DevicePairingKinds.ConfirmOnly | DevicePairingKinds.ConfirmPinMatch | DevicePairingKinds.DisplayPin | DevicePairingKinds.ProvidePin;
        var r = await custom.PairAsync(kinds, DevicePairingProtectionLevel.Default);
        if (r.Status is not (DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired))
            throw new InvalidOperationException($"Pairing failed ({r.Status}). Pair the printer in Windows Settings > Bluetooth & devices, then try again.");
    }

    public static async Task<PrinterLink> ConnectAsync(string deviceId, Action<string> log, CancellationToken ct)
    {
        var info = await DeviceInformation.CreateFromIdAsync(deviceId);
        if (!info.Pairing.IsPaired) await PairAsync(deviceId, log);

        for (int attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var device = await BluetoothDevice.FromIdAsync(deviceId) ?? throw new InvalidOperationException("Printer not found. Is it paired?");
            try
            {
                var services = await device.GetRfcommServicesForIdAsync(RfcommServiceId.SerialPort, BluetoothCacheMode.Uncached);
                if (services.Services.Count == 0) services = await device.GetRfcommServicesForIdAsync(RfcommServiceId.SerialPort, BluetoothCacheMode.Cached);
                if (services.Services.Count > 0)
                {
                    var svc = services.Services[0];
                    var socket = new StreamSocket();
                    await socket.ConnectAsync(svc.ConnectionHostName, svc.ConnectionServiceName,
                        SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication).AsTask(ct);
                    log($"Connected to {device.Name}");
                    return new RfcommLink(device, socket);
                }
                log($"Connect attempt {attempt}: printer not answering ({services.Error})");
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log($"Connect attempt {attempt}: {ex.Message}"); }
            device.Dispose();
            if (attempt >= 3) throw new InvalidOperationException("Could not connect to the printer. Make sure it's on and not connected to a phone, then try again.");
            await Task.Delay(2000, ct);
        }
    }

    async Task ReadLoop()
    {
        var input = _socket.InputStream.AsStreamForRead(0);
        var buf = new List<byte>();
        var chunk = new byte[256];
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                int n = await input.ReadAsync(chunk, _stop.Token);
                if (n <= 0) break;
                buf.AddRange(chunk.AsSpan(0, n));
                // Split the stream into 32-byte status blocks (80 20 …) and anything else.
                while (buf.Count > 0)
                {
                    if (buf[0] == 0x80 && (buf.Count < 2 || buf[1] == 0x20))
                    {
                        if (buf.Count < 32) break;   // wait for the rest of the block
                        Statuses.Writer.TryWrite(new PrinterStatus(buf.GetRange(0, 32).ToArray()));
                        buf.RemoveRange(0, 32);
                    }
                    else
                    {
                        int end = buf.IndexOf(0x80);
                        if (end <= 0) end = buf.Count;
                        Replies.Writer.TryWrite(buf.GetRange(0, end).ToArray());
                        buf.RemoveRange(0, end);
                    }
                }
            }
        }
        catch { }
    }

    public override async Task WriteAsync(byte[] data, CancellationToken ct)
    {
        await _out.WriteAsync(data, ct);
        await _out.FlushAsync(ct);
    }

    public override async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _socket.Dispose();
        try { await _reader.WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
        _device.Dispose();
    }
}
