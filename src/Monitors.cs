using System.Runtime.InteropServices;
using System.Text;

namespace AlexaMonitores;

/// Troca de entrada dos monitores via DDC/CI (VCP 0x60), identificando cada um por modelo e conector
/// ("ABC1234/UID256"). O número do DISPLAY não serve: o Windows renumera ao reiniciar.
static class Monitors
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PM { public IntPtr h; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string d; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MI
    {
        public int cb; public int l, t, r, b, wl, wt, wr, wb; public uint f;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dev;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DD
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string desc;
        public uint flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string key;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string dev, uint i, ref DD d, uint flags);

    /// Nome estável da tela ("MODELO/UIDn"), tirado do caminho DISPLAY#MODELO#...UIDn#. Vazio se não der para saber.
    static string StableId(string dev)
    {
        var d = new DD { cb = Marshal.SizeOf<DD>() };
        if (!EnumDisplayDevices(dev, 0, ref d, 1)) return "";
        var p = d.id.Split('#');
        int u = p.Length > 2 ? p[2].LastIndexOf("UID", StringComparison.OrdinalIgnoreCase) : -1;
        return u < 0 ? "" : $"{p[1]}/{p[2][u..]}";
    }

    delegate bool EnumProc(IntPtr hMon, IntPtr hdc, IntPtr rc, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, EnumProc cb, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr h, ref MI mi);
    [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h, out uint n);
    [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr h, uint n, [Out] PM[] a);
    [DllImport("dxva2.dll")] static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, IntPtr type, out uint cur, out uint max);
    [DllImport("dxva2.dll")] static extern bool SetVCPFeature(IntPtr h, byte code, uint val);
    [DllImport("dxva2.dll")] static extern bool GetCapabilitiesStringLength(IntPtr h, out uint n);
    [DllImport("dxva2.dll", CharSet = CharSet.Ansi)] static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr h, StringBuilder s, uint n);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint n, PM[] a);

    static readonly object Lock = new();   // DDC é lento e serial; uma conversa por vez

    static bool With(string dev, Func<IntPtr, bool> f)
    {
        bool ok = false;
        lock (Lock)
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hm, _, _, _) =>
            {
                var mi = new MI { cb = Marshal.SizeOf<MI>() };
                if (!GetMonitorInfo(hm, ref mi) || !string.Equals(StableId(mi.dev), dev, StringComparison.OrdinalIgnoreCase)) return true;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hm, out var n) || n == 0) return true;
                var arr = new PM[n];
                if (GetPhysicalMonitorsFromHMONITOR(hm, n, arr)) { ok = f(arr[0].h); DestroyPhysicalMonitors(n, arr); }
                return false;
            }, IntPtr.Zero);
        return ok;
    }

    public static bool Send(string dev, uint code) => With(dev, h => SetVCPFeature(h, 0x60, code));

    /// Todas as telas do Windows, com a entrada atual e as que o monitor diz aceitar.
    public static List<string> List()
    {
        var devs = new List<string>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hm, _, _, _) =>
        {
            var mi = new MI { cb = Marshal.SizeOf<MI>() };
            if (GetMonitorInfo(hm, ref mi)) devs.Add($"{StableId(mi.dev)}|{mi.l},{mi.t}");
            return true;
        }, IntPtr.Zero);
        return devs.Select(d =>
        {
            var p = d.Split('|'); int v = -1; string caps = "";
            for (int i = 0; i < 3 && v < 0; i++) { v = Get(p[0]); if (v < 0) Thread.Sleep(300); }
            With(p[0], h =>
            {
                if (!GetCapabilitiesStringLength(h, out var n) || n is 0 or > 65536) return false;
                var sb = new StringBuilder((int)n + 1);
                if (CapabilitiesRequestAndCapabilitiesReply(h, sb, n)) caps = sb.ToString();
                return true;
            });
            var g = System.Text.RegularExpressions.Regex.Match(caps, @"[ (]60\(([^)]*)\)").Groups[1].Value;
            var ins = g.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => Name(Convert.ToInt32(x, 16)));
            return $"{p[0]} (posição {p[1]}): {(v < 0 ? "não respondeu ao DDC/CI" : "entrada atual " + Name(v))}; aceita: {(g == "" ? "não informou" : string.Join(", ", ins))}";
        }).ToList();
    }

    static string Name(int v) => v + (v switch { 1 => " VGA", 3 => " DVI", 15 => " DisplayPort 1", 16 => " DisplayPort 2", 17 => " HDMI 1", 18 => " HDMI 2", 27 => " USB-C", _ => "" });

    public static int Get(string dev) { uint cur = 0; return With(dev, h => GetVCPFeatureAndVCPFeatureReply(h, 0x60, IntPtr.Zero, out cur, out _)) ? (int)cur : -1; }

    /// "ligar" ou "desligar". Um monitor que está no outro PC às vezes nem responde; ninguém responder = "ligar".
    public static string State(MonitorCfg[] mons)
    {
        foreach (var m in mons)
        {
            int v = Get(m.Display);
            if (v == m.Ligar) return "ligar";
            if (v == m.Desligar) return "desligar";
        }
        return "ligar";
    }

    /// Manda todos para o modo pedido e confere. O "ok" do DDC não basta: há monitor que, fora deste PC, aceita o
    /// 1º comando sem trocar. Repete só em quem não chegou. Quem não responde à leitura vale pelo envio.
    public static bool Set(MonitorCfg[] mons, string mode)
    {
        uint Alvo(MonitorCfg m) => mode == "ligar" ? m.Ligar : m.Desligar;
        var pend = mons.ToList();
        var unread = new HashSet<MonitorCfg>();   // envio aceito, leitura sem resposta
        for (int i = 0; i < 4 && pend.Count > 0; i++)
        {
            var sent = pend.Where(m => With(m.Display, h => SetVCPFeature(h, 0x60, Alvo(m)))).ToHashSet();
            Thread.Sleep(2000);   // o monitor demora a trocar e a voltar a responder
            foreach (var m in pend.ToArray())
            {
                int v = Get(m.Display);
                if (v == Alvo(m)) { pend.Remove(m); continue; }
                if (v < 0 && sent.Contains(m)) unread.Add(m); else unread.Remove(m);
            }
        }
        return pend.All(unread.Contains);
    }
}
