// Alexa → monitores, pela rede local. Finge ser duas tomadas WeMo e só sabe trocar a entrada dos monitores.
// Segurança: aceita apenas o IP do Echo (aqui e no firewall), só IPv4 da placa que alcança o Echo, sem privilégios
// de administrador. Nada do que chega pela rede vira comando.
using System.Net;
using System.Net.Sockets;
using System.Text;
using AlexaMonitores;

const string Ssdp = "239.255.255.250";
// Diagnóstico: use com "| Out-Host" no PowerShell para ver a saída.
if (args is ["listar"]) { foreach (var l in Monitors.List()) Console.WriteLine(l); return; }
if (args is ["testar", var disp, var code, ..]) { Try(disp, uint.Parse(code)); return; }

bool test = args.Contains("--teste");   // 127.0.0.1, sem descoberta e sem trocar monitores
var dir = AppContext.BaseDirectory;   // Arquivos de Programas: só leitura para este processo
var logDir = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlexaMonitores")).FullName;
var gate = new object();

var cfg = Config.Load(Path.Combine(dir, "config.json"));
var echo = test ? IPAddress.Loopback : IPAddress.Parse(cfg.EchoIp);

using var mutex = new Mutex(true, test ? "AlexaMonitores.Teste" : "AlexaMonitores", out bool first);
if (!first) return;

// Portas abaixo de 49152: acima disso o Windows (Hyper-V/WinNAT) reserva faixas sorteadas a cada boot.
// Série e porta fixas: o Echo reconhece o aparelho já cadastrado.
var plugs = new[]
{
    new Plug(cfg.Nome, cfg.Serie + "1", 38877),           // ligar / desligar = os dois modos
    new Plug(cfg.NomeAlternar, cfg.Serie + "2", 38878),   // ligar = troca; fica sempre "desligada"
};

string fake = "desligar";
string State() => test ? fake : Monitors.State(cfg.Monitores);
bool Set(string mode) { if (test) { Thread.Sleep(1500); fake = mode; return true; } return Monitors.Set(cfg.Monitores, mode); }

// ---------- Trocas: uma por vez, fora da thread de rede (o Echo desiste se a resposta demorar) ----------
string? pending = null;          // último pedido vence
bool busy = false;
var lastToggle = DateTime.MinValue;

void Request(string cmd)
{
    lock (gate)
    {
        if (cmd == "alternar")
        {
            // Repetição do Echo não pode desfazer a troca
            if (busy || pending != null || DateTime.Now - lastToggle < TimeSpan.FromSeconds(10)) { Log("alternar ignorado (repetido)"); return; }
            lastToggle = DateTime.Now;
        }
        else plugs[0].On = cmd == "ligar";
        pending = cmd;
        if (busy) return;
        busy = true;
    }
    _ = Task.Run(Work);
}

void Work()
{
    while (true)
    {
        string cmd;
        lock (gate) { if (pending == null) { busy = false; return; } cmd = pending; pending = null; }
        try
        {
            var mode = cmd != "alternar" ? cmd : State() == "desligar" ? "ligar" : "desligar";
            bool ok = Set(mode);
            lock (gate) if (pending == null) plugs[0].On = (ok ? mode : State()) == "ligar";
            Log($"{cmd} -> {mode}: {(ok ? "ok" : "algum monitor não trocou")}");
        }
        catch (Exception e) { Log("erro ao trocar: " + e.Message); }
        lock (gate) if (cmd == "alternar") lastToggle = DateTime.Now;
        Thread.Sleep(5000);   // no máximo uma troca a cada 5 s; pedidos nesse meio viram um só (o último)
    }
}

// ---------- Rede ----------
CancellationTokenSource? net = null;
IPAddress? ip = null;
string lastErr = "";
var opened = DateTime.MinValue;
while (true)
{
    var want = test ? IPAddress.Loopback : LocalIp();
    // Reabre se o IP mudou e, por garantia, a cada 5 min (suspender o PC derruba a inscrição multicast)
    if (net != null && (!Equals(want, ip) || net.IsCancellationRequested || DateTime.Now - opened > TimeSpan.FromMinutes(5)))
    { net.Cancel(); net = null; Thread.Sleep(300); }
    if (net == null && want != null)
    {
        var mine = net = new CancellationTokenSource();
        if (!Equals(ip, want)) Log($"ouvindo em {want}, só para {echo}");
        ip = want; opened = DateTime.Now;
        foreach (var p in plugs) _ = Guard(() => Http(p, want, mine.Token), mine);
        if (!test) _ = Guard(() => Discovery(want, mine.Token), mine);
        _ = Task.Run(() => { try { var on = State() == "ligar"; lock (gate) if (!busy) plugs[0].On = on; } catch { } });
    }
    if (want == null) ip = null;
    Thread.Sleep(5000);
}

// Manda um monitor para outra entrada e o traz de volta após 15 s, repetindo até ele obedecer.
static void Try(string disp, uint code)
{
    int home = Monitors.Get(disp);
    for (int i = 0; i < 5 && home < 0; i++) { Thread.Sleep(500); home = Monitors.Get(disp); }
    if (home < 0) { Console.WriteLine("O monitor não responde: teste cancelado, nada foi trocado."); return; }
    Console.WriteLine($"Entrada atual: {home}. Indo para {code} por 15 segundos...");
    try { Monitors.Send(disp, code); Thread.Sleep(15000); Console.WriteLine($"Leitura enquanto fora: {Monitors.Get(disp)} (-1 = não respondeu)"); }
    finally
    {
        bool back = false;
        for (int i = 1; i <= 20 && !back; i++)
        {
            Monitors.Send(disp, (uint)home); Thread.Sleep(3000);
            if (back = Monitors.Get(disp) == home) Console.WriteLine($"VOLTOU na tentativa {i}. Este monitor serve.");
        }
        if (!back) Console.WriteLine("NÃO VOLTOU. Use o botão do monitor e deixe este monitor de fora.");
    }
}

// IP da placa que alcança o Echo (connect de UDP não manda pacote). Nunca 0.0.0.0.
IPAddress? LocalIp()
{
    try
    {
        using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
        s.Connect(echo, 9);
        var a = ((IPEndPoint)s.LocalEndPoint!).Address;
        // Só se o PC estiver na mesma rede /24 do Echo: em outra rede não abre nada
        return a.GetAddressBytes().AsSpan(0, 3).SequenceEqual(echo.GetAddressBytes().AsSpan(0, 3)) ? a : null;
    }
    catch { return null; }
}

// Qualquer falha de rede derruba o conjunto; o laço principal reabre em até 5 s.
async Task Guard(Func<Task> f, CancellationTokenSource c)
{
    try { await Task.Run(f); } catch (OperationCanceledException) { } catch (Exception e) { if (lastErr != e.Message) Log("rede: " + (lastErr = e.Message)); }   // não repete a cada 5 s
    c.Cancel();
}

async Task Http(Plug p, IPAddress local, CancellationToken ct)
{
    var l = new TcpListener(local, p.Port);
    l.Start(4);
    try
    {
        while (true)
        {
            using var c = await l.AcceptTcpClientAsync(ct);
            try
            {
                var from = ((IPEndPoint)c.Client.RemoteEndPoint!).Address;
                if (!from.Equals(echo)) { Log($"RECUSADO {from}"); continue; }
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(4000);
                await Serve(c.GetStream(), p, limit.Token);
            }
            catch (Exception) when (!ct.IsCancellationRequested) { /* conexão ruim: segue para a próxima */ }
        }
    }
    finally { l.Stop(); }
}

async Task Serve(NetworkStream s, Plug p, CancellationToken ct)
{
    var buf = new byte[8192];
    int len = 0, head = -1, need = int.MaxValue;
    while (len < need)
    {
        if (len == buf.Length) return;   // grande demais
        int n = await s.ReadAsync(buf.AsMemory(len), ct);
        if (n == 0) return;
        len += n;
        if (head < 0 && (head = buf.AsSpan(0, len).IndexOf("\r\n\r\n"u8)) >= 0)
        {
            var cl = Encoding.ASCII.GetString(buf, 0, head).Split("\r\n").FirstOrDefault(x => x.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
            need = head + 4 + (cl != null && int.TryParse(cl[15..], out var k) && k is >= 0 and <= 8192 ? k : 0);
        }
    }
    string h = Encoding.ASCII.GetString(buf, 0, head), body = Encoding.ASCII.GetString(buf, head + 4, len - head - 4);
    var line = h.Split("\r\n")[0];
    string? reply = null;
    if (line.StartsWith("GET /setup.xml ")) reply = Xml.Setup(p);
    else if (line.StartsWith("GET /eventservice.xml ")) reply = Xml.Event;
    else if (line.StartsWith("POST /upnp/control/basicevent1 "))
    {
        bool on = body.Contains("<BinaryState>1<"), off = body.Contains("<BinaryState>0<");
        if (h.Contains("#SetBinaryState") && on != off)
        {
            if (p == plugs[0]) Request(on ? "ligar" : "desligar");
            else if (on) Request("alternar");
            reply = Xml.Soap("SetBinaryState", "BinaryState", on ? "1" : "0");
        }
        else if (h.Contains("#GetBinaryState")) reply = Xml.Soap("GetBinaryState", "BinaryState", p.On ? "1" : "0");
        else if (h.Contains("#GetFriendlyName")) reply = Xml.Soap("GetFriendlyName", "FriendlyName", p.Name);
    }
    var data = Encoding.UTF8.GetBytes(reply ?? "");
    await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(reply == null ? "404 Not Found" : "200 OK")}\r\nCONTENT-LENGTH: {data.Length}\r\n" +
        $"CONTENT-TYPE: text/xml; charset=\"utf-8\"\r\nDATE: {DateTime.UtcNow:R}\r\nEXT:\r\nSERVER: Unspecified, UPnP/1.0, Unspecified\r\nX-User-Agent: redsonic\r\nCONNECTION: close\r\n\r\n"), ct);
    await s.WriteAsync(data, ct);
}

// O Echo pergunta em multicast quem está na rede; responde uma vez por tomada, só a ele.
async Task Discovery(IPAddress local, CancellationToken ct)
{
    using var u = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    u.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);   // o Windows também usa a 1900
    u.IOControl(unchecked((int)0x9800000C), [0, 0, 0, 0], null);   // SIO_UDP_CONNRESET: ICMP não derruba o socket
    u.Bind(new IPEndPoint(local, 1900));
    u.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(IPAddress.Parse(Ssdp), local));
    var buf = new byte[2048];
    while (true)
    {
        var r = await u.ReceiveFromAsync(buf, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), ct);
        if (!((IPEndPoint)r.RemoteEndPoint).Address.Equals(echo)) continue;
        var msg = Encoding.ASCII.GetString(buf, 0, r.ReceivedBytes);
        if (!msg.StartsWith("M-SEARCH")) continue;
        var st = msg.Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.StartsWith("ST:", StringComparison.OrdinalIgnoreCase))?[3..].Trim();
        if (st is "ssdp:all") st = "upnp:rootdevice";
        if (st is not ("upnp:rootdevice" or "urn:Belkin:device:**")) continue;
        foreach (var p in plugs)
            await u.SendToAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age=86400\r\nDATE: {DateTime.UtcNow:R}\r\nEXT:\r\nLOCATION: http://{local}:{p.Port}/setup.xml\r\n" +
                "OPT: \"http://schemas.upnp.org/upnp/1/0/\"; ns=01\r\n01-NLS: b9200ebb-736d-4b93-bf03-835149d13983\r\n" +
                $"SERVER: Unspecified, UPnP/1.0, Unspecified\r\nX-User-Agent: redsonic\r\nST: {st}\r\nUSN: uuid:Socket-1_0-{p.Serial}::{st}\r\n\r\n"),
                SocketFlags.None, r.RemoteEndPoint, ct);
    }
}

void Log(string m)
{
    try
    {
        lock (gate)
        {
            var f = new FileInfo(Path.Combine(logDir, "alexa.log"));
            if (f.Exists && f.Length > 200_000) f.Delete();
            File.AppendAllText(f.FullName, $"{DateTime.Now:s} {m}\n");
        }
    }
    catch { }
}

class Plug(string name, string serial, int port)
{
    public string Name = name, Serial = serial;
    public int Port = port;
    public volatile bool On;
}

static class Xml
{
    public static string Soap(string action, string field, string value) =>
        $"<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body><u:{action}Response xmlns:u=\"urn:Belkin:service:basicevent:1\"><{field}>{value}</{field}></u:{action}Response></s:Body></s:Envelope>";

    public static string Setup(Plug p) =>
        $"<?xml version=\"1.0\"?><root xmlns=\"urn:Belkin:device-1-0\"><specVersion><major>1</major><minor>0</minor></specVersion><device><deviceType>urn:Belkin:device:controllee:1</deviceType><friendlyName>{p.Name}</friendlyName><manufacturer>Belkin International Inc.</manufacturer><modelName>Emulated Socket</modelName><modelNumber>3.1415</modelNumber><UDN>uuid:Socket-1_0-{p.Serial}</UDN><serialNumber>{p.Serial}</serialNumber><binaryState>{(p.On ? 1 : 0)}</binaryState><serviceList><service><serviceType>urn:Belkin:service:basicevent:1</serviceType><serviceId>urn:Belkin:serviceId:basicevent1</serviceId><controlURL>/upnp/control/basicevent1</controlURL><eventSubURL>/upnp/event/basicevent1</eventSubURL><SCPDURL>/eventservice.xml</SCPDURL></service></serviceList></device></root>";

    public static readonly string Event = "<?xml version=\"1.0\"?><scpd xmlns=\"urn:Belkin:service-1-0\"><actionList>" +
        string.Concat(new[] { "Set", "Get" }.Select(a => $"<action><name>{a}BinaryState</name><argumentList><argument><retval/><name>BinaryState</name><relatedStateVariable>BinaryState</relatedStateVariable><direction>{(a == "Set" ? "in" : "out")}</direction></argument></argumentList></action>")) +
        "</actionList><serviceStateTable><stateVariable sendEvents=\"yes\"><name>BinaryState</name><dataType>Boolean</dataType><defaultValue>0</defaultValue></stateVariable></serviceStateTable></scpd>";
}
