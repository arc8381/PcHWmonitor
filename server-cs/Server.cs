using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace PcHwMonitor;

sealed record PhoneInfo(Guid Id, string Name, string Ip, string KeyHash, DateTime ConnectedSince);

sealed class Server
{
    const int Port = 8765, DiscoveryPort = 8766, IntervalMs = 500;
    // Same folder and file formats as the Python server, so paired phones stay paired.
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PcHwMonitor");
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    readonly string store = Path.Combine(Dir, "phones.txt");
    readonly SemaphoreSlim asking = new(1);
    readonly object storeLock = new();
    readonly Sensors sensors = new();
    readonly ConcurrentDictionary<Guid, CancellationTokenSource> sessions = new();
    readonly CancellationTokenSource shutdown = new();
    TcpListener listener;
    X509Certificate2 cert;
    volatile byte[] latest;
    volatile bool paused;

    public string Pin { get; private set; } = "";
    public string ShortPin { get; private set; } = "";
    public bool Paused => paused;
    public string LocalIp => GetBestLanIp();
    public ConcurrentDictionary<Guid, PhoneInfo> Phones { get; } = new();
    public event Action StateChanged;

    public void Start()
    {
        cert = LoadCertificate();
        var spkiHash = SHA256.HashData(cert.PublicKey.ExportSubjectPublicKeyInfo());
        Pin = "sha256/" + Convert.ToBase64String(spkiHash);
        ShortPin = $"{spkiHash[0]:X2}:{spkiHash[1]:X2}:\u2026:{spkiHash[^1]:X2}";
        new Thread(Sample) { IsBackground = true }.Start();
        listener = new TcpListener(IPAddress.Any, Port);
        listener.Start();
        _ = Task.Run(AcceptLoop);
        _ = Task.Run(Announce);
    }

    public void Stop()
    {
        try { shutdown.Cancel(); } catch { }
        try { listener?.Stop(); } catch { }
        DisconnectAll();
    }

    public void SetPaused(bool value)
    {
        if (paused == value) return;
        paused = value;
        if (value) DisconnectAll();
        NotifyStateChanged();
    }

    public void RemovePhone(Guid id)
    {
        if (Phones.TryRemove(id, out var phone))
        {
            if (sessions.TryRemove(id, out var cts))
            {
                try { cts.Cancel(); } catch { }
            }
            RemoveApprovedHash(phone.KeyHash);
            NotifyStateChanged();
        }
    }

    public void ForgetPhones()
    {
        lock (storeLock)
        {
            if (File.Exists(store)) File.Delete(store);
        }
        DisconnectAll();
        NotifyStateChanged();
    }

    void DisconnectAll()
    {
        foreach (var pair in sessions.ToArray())
        {
            if (sessions.TryRemove(pair.Key, out var cts))
            {
                try { cts.Cancel(); } catch { }
            }
        }
    }

    void NotifyStateChanged()
    {
        try { StateChanged?.Invoke(); } catch { }
    }

    async Task AcceptLoop()
    {
        while (!shutdown.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(shutdown.Token); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch { continue; }
            if (paused)
            {
                client.Dispose();
                continue;
            }
            _ = Handle(client);
        }
    }

    void Sample()
    {
        while (!shutdown.IsCancellationRequested)
        {
            if (!paused)
            {
                try { latest = JsonSerializer.SerializeToUtf8Bytes(sensors.Read(), Json); }
                catch (Exception e)
                {
                    try { File.WriteAllText(Path.Combine(Dir, "error.log"), e.ToString()); } catch { }
                }
            }
            Thread.Sleep(IntervalMs);
        }
    }

    static X509Certificate2 LoadCertificate()
    {
        Directory.CreateDirectory(Dir);
        string pem = Path.Combine(Dir, "server.pem"), key = Path.Combine(Dir, "server.key");
        if (!File.Exists(pem) || !File.Exists(key))
        {
            using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=" + Environment.MachineName, ec, HashAlgorithmName.SHA256);
            using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
            File.WriteAllText(pem, made.ExportCertificatePem());
            File.WriteAllText(key, ec.ExportPkcs8PrivateKeyPem());
        }
        using var loaded = X509Certificate2.CreateFromPemFile(pem, key);
        // Windows TLS needs the key re-imported from PKCS#12.
        return X509CertificateLoader.LoadPkcs12(loaded.Export(X509ContentType.Pkcs12), null);
    }

    static string GetBestLanIp()
    {
        string fallback = null;
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)) continue;
            var desc = nic.Description ?? "";
            if (desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase) || desc.Contains("VPN", StringComparison.OrdinalIgnoreCase)) continue;
            var props = nic.GetIPProperties();
            var hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            foreach (var a in props.UnicastAddresses)
            {
                if (a.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a.Address)) continue;
                var ip = a.Address.ToString();
                if (ip.StartsWith("169.254.")) continue;
                if (hasGateway) return ip;
                fallback ??= ip;
            }
        }
        return fallback ?? "127.0.0.1";
    }

    static bool SameNetwork(IPAddress ip) => IPAddress.IsLoopback(ip) || NetworkInterface.GetAllNetworkInterfaces()
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
        .Any(a => new System.Net.IPNetwork(Mask(a.Address, a.PrefixLength), a.PrefixLength).Contains(ip));

    static IPAddress Mask(IPAddress address, int prefix)
    {
        var bytes = address.GetAddressBytes();
        for (var i = 0; i < 4; i++) bytes[i] &= (byte)(0xFF << (8 - Math.Clamp(prefix - i * 8, 0, 8)));
        return new IPAddress(bytes);
    }

    async Task Handle(TcpClient client)
    {
        var id = Guid.NewGuid();
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
        sessions[id] = sessionCts;
        try
        {
            using var _ = client;
            var ip = ((IPEndPoint)client.Client.RemoteEndPoint).Address;
            if (paused || !SameNetwork(ip)) return;
            using var tls = new SslStream(client.GetStream());
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token);
            limit.CancelAfter(10_000);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = cert }, limit.Token);

            var head = new StringBuilder();
            var one = new byte[1];
            while (!head.ToString().EndsWith("\r\n\r\n"))
            {
                if (head.Length > 8192 || await tls.ReadAsync(one, limit.Token) == 0) return;
                head.Append((char)one[0]);
            }
            var wsKey = head.ToString().Split("\r\n")
                .FirstOrDefault(l => l.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))?.Split(':', 2)[1].Trim();
            if (wsKey == null)
            {
                await tls.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 11\r\nConnection: close\r\n\r\n{\"ok\":true}"));
                return;
            }
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(wsKey + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await tls.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"));
            using var ws = WebSocket.CreateFromStream(tls, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(20) });

            var buffer = new byte[4096];
            var got = await ws.ReceiveAsync(buffer.AsMemory(), limit.Token);
            using var doc = JsonDocument.Parse(buffer.AsMemory(0, got.Count));
            var root = doc.RootElement;
            var secret = root.TryGetProperty("token", out var tokEl) ? tokEl.GetString() ?? "" : "";
            var deviceName = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString()?.Trim() : null;
            var ipText = ip.ToString();
            var keyHash = HashSecret(secret);
            if (paused || !await Approve(ipText, secret, keyHash))
            {
                await ws.CloseAsync(WebSocketCloseStatus.PolicyViolation, "not approved", CancellationToken.None);
                return;
            }
            if (paused || sessionCts.IsCancellationRequested)
            {
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "paused", CancellationToken.None);
                return;
            }

            var displayName = string.IsNullOrWhiteSpace(deviceName) ? ipText : deviceName;
            Phones[id] = new PhoneInfo(id, displayName, ipText, keyHash, DateTime.Now);
            NotifyStateChanged();

            var name = Environment.MachineName;
            await Send(ws, JsonSerializer.SerializeToUtf8Bytes(new { type = "welcome", intervalMs = IntervalMs, serverName = name, source = "lhm-lib", pcName = name }, Json), sessionCts.Token);
            var reading = ws.ReceiveAsync(buffer.AsMemory(), sessionCts.Token).AsTask();
            // A hidden phone gets nothing unless a temperature reaches one of its limits.
            bool hidden = false, wasOver = false;
            double? cpuLimit = null, gpuLimit = null;
            var live = 0.0; // seconds between notification readings; 0 = alerts only
            var lastSent = DateTime.MinValue;
            while (ws.State == WebSocketState.Open && !paused && !sessionCts.IsCancellationRequested)
            {
                if (reading.IsCompleted)
                {
                    var message = await reading;
                    if (message.MessageType == WebSocketMessageType.Close) break;
                    try
                    {
                        using var watch = JsonDocument.Parse(buffer.AsMemory(0, message.Count));
                        var w = watch.RootElement;
                        if (w.GetProperty("type").GetString() == "watch")
                        {
                            hidden = w.GetProperty("hidden").GetBoolean();
                            cpuLimit = Number(w, "cpu");
                            live = Number(w, "live") ?? 0;
                            gpuLimit = Number(w, "gpu");
                        }
                    }
                    catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { }
                    reading = ws.ReceiveAsync(buffer.AsMemory(), sessionCts.Token).AsTask();
                }
                var data = latest;
                if (data != null)
                {
                    var over = hidden && (Hot(data, "cpu", cpuLimit) || Hot(data, "gpu", gpuLimit));
                    // One more reading after cooling down lets the phone reset its timer.
                    var age = DateTime.UtcNow - lastSent;
                    if (!hidden || (over || wasOver) && age >= TimeSpan.FromSeconds(2)
                        || live > 0 && age >= TimeSpan.FromSeconds(live))
                    {
                        await Send(ws, data, sessionCts.Token);
                        lastSent = DateTime.UtcNow;
                        wasOver = over;
                    }
                }
                await Task.Delay(IntervalMs, sessionCts.Token);
            }
            if (ws.State == WebSocketState.Open && (paused || sessionCts.IsCancellationRequested))
            {
                try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, paused ? "paused" : "removed", CancellationToken.None); } catch { }
            }
        }
        catch { /* a dropped phone is normal */ }
        finally
        {
            sessions.TryRemove(id, out _);
            if (Phones.TryRemove(id, out _)) NotifyStateChanged();
        }
    }

    static double? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    static bool Hot(byte[] status, string part, double? limit)
    {
        if (limit == null) return false;
        using var doc = JsonDocument.Parse(status);
        return doc.RootElement.TryGetProperty(part, out var p) && p.ValueKind == JsonValueKind.Object
            && Number(p, "tempC") >= limit;
    }

    static async Task Send(WebSocket ws, byte[] data, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(5000);
        await ws.SendAsync(data, WebSocketMessageType.Text, true, limit.Token);
    }

    static string HashSecret(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    void RemoveApprovedHash(string keyHash)
    {
        lock (storeLock)
        {
            if (!File.Exists(store)) return;
            var remaining = File.ReadAllLines(store)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 && !string.Equals(l, keyHash, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (remaining.Length == 0) File.Delete(store);
            else File.WriteAllLines(store, remaining);
        }
    }

    async Task<bool> Approve(string ip, string secret, string key)
    {
        if (secret.Length < 32) return false;
        await asking.WaitAsync();
        try
        {
            lock (storeLock)
            {
                if (File.Exists(store) && File.ReadAllLines(store).Select(l => l.Trim()).Contains(key, StringComparer.OrdinalIgnoreCase)) return true;
            }
            var yes = MessageBox.Show($"Allow the phone at {ip}?\n\nThe phone's certificate prompt must show:\n{Pin}\n({ShortPin})",
                "PC HW Monitor", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2,
                MessageBoxOptions.DefaultDesktopOnly) == DialogResult.Yes;
            if (yes)
            {
                lock (storeLock)
                {
                    File.AppendAllText(store, key + "\n");
                }
            }
            return yes;
        }
        finally { asking.Release(); }
    }

    async Task Announce()
    {
        using var udp = new UdpClient { EnableBroadcast = true };
        while (!shutdown.IsCancellationRequested)
        {
            if (!paused)
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up))
                foreach (var a in nic.GetIPProperties().UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address)))
                {
                    var target = a.Address.GetAddressBytes();
                    var mask = a.IPv4Mask.GetAddressBytes();
                    for (var i = 0; i < 4; i++) target[i] |= (byte)~mask[i];
                    var packet = JsonSerializer.SerializeToUtf8Bytes(new { magic = "PCHW", name = Environment.MachineName, ip = a.Address.ToString(), port = Port, version = "2.0", tls = true });
                    try { await udp.SendAsync(packet, packet.Length, new IPEndPoint(new IPAddress(target), DiscoveryPort)); }
                    catch (SocketException) { }
                }
            }
            try { await Task.Delay(3000, shutdown.Token); }
            catch (OperationCanceledException) { break; }
        }
    }
}
