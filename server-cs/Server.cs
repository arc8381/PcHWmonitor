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

sealed class Server
{
    const int Port = 8765, DiscoveryPort = 8766, IntervalMs = 500;
    // Same folder and file formats as the Python server, so paired phones stay paired.
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PcHwMonitor");
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    readonly string store = Path.Combine(Dir, "phones.txt");
    readonly SemaphoreSlim asking = new(1);
    readonly Sensors sensors = new();
    X509Certificate2 cert;
    volatile byte[] latest;
    public string Pin { get; private set; }
    public ConcurrentDictionary<Guid, string> Phones { get; } = new();

    public void Start()
    {
        cert = LoadCertificate();
        Pin = "sha256/" + Convert.ToBase64String(SHA256.HashData(cert.PublicKey.ExportSubjectPublicKeyInfo()));
        new Thread(Sample) { IsBackground = true }.Start();
        var listener = new TcpListener(IPAddress.Any, Port);
        listener.Start();
        _ = Task.Run(async () => { while (true) _ = Handle(await listener.AcceptTcpClientAsync()); });
        _ = Task.Run(Announce);
    }

    public void ForgetPhones() => File.Delete(store);

    void Sample()
    {
        while (true)
        {
            try { latest = JsonSerializer.SerializeToUtf8Bytes(sensors.Read(), Json); }
            catch (Exception e) { File.WriteAllText(Path.Combine(Dir, "error.log"), e.ToString()); }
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
        try
        {
            using var _ = client;
            var ip = ((IPEndPoint)client.Client.RemoteEndPoint).Address;
            if (!SameNetwork(ip)) return;
            using var tls = new SslStream(client.GetStream());
            using var limit = new CancellationTokenSource(10_000);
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
            var secret = JsonDocument.Parse(buffer.AsMemory(0, got.Count)).RootElement.GetProperty("token").GetString() ?? "";
            if (!await Approve(ip.ToString(), secret))
            {
                await ws.CloseAsync(WebSocketCloseStatus.PolicyViolation, "not approved", default);
                return;
            }
            Phones[id] = $"{ip}   connected since {DateTime.Now:HH:mm}";
            var name = Environment.MachineName;
            await Send(ws, JsonSerializer.SerializeToUtf8Bytes(new { type = "welcome", intervalMs = IntervalMs, serverName = name, source = "lhm-lib", pcName = name }, Json));
            var reading = ws.ReceiveAsync(buffer.AsMemory(), default).AsTask();
            while (ws.State == WebSocketState.Open && !reading.IsCompleted)
            {
                if (latest != null) await Send(ws, latest);
                await Task.Delay(IntervalMs);
            }
        }
        catch { /* a dropped phone is normal */ }
        finally { Phones.TryRemove(id, out _); }
    }

    static async Task Send(WebSocket ws, byte[] data)
    {
        using var limit = new CancellationTokenSource(5000);
        await ws.SendAsync(data, WebSocketMessageType.Text, true, limit.Token);
    }

    async Task<bool> Approve(string ip, string secret)
    {
        if (secret.Length < 32) return false;
        var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
        await asking.WaitAsync();
        try
        {
            if (File.Exists(store) && File.ReadAllLines(store).Contains(key)) return true;
            var yes = MessageBox.Show($"Allow the phone at {ip}?\n\nThe phone's certificate prompt must show:\n{Pin}",
                "PC HW Monitor", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2,
                MessageBoxOptions.DefaultDesktopOnly) == DialogResult.Yes;
            if (yes) File.AppendAllText(store, key + "\n");
            return yes;
        }
        finally { asking.Release(); }
    }

    async Task Announce()
    {
        using var udp = new UdpClient { EnableBroadcast = true };
        while (true)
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
            await Task.Delay(3000);
        }
    }
}
