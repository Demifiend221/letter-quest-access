// 64-bit speech helper. Reads one UTF-8 message per line from stdin and speaks it through Prism.
// First character of a line: I = interrupt and speak, Q = queue, X = stop.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

static class PrismSpeaker
{
    const string D = "prism.dll";
    const CallingConvention CC = CallingConvention.Cdecl;

    [StructLayout(LayoutKind.Sequential)]
    struct Config
    {
        public byte version; public IntPtr registry, callback, userdata;
        public uint poll, debounce, backoff; public byte power; public IntPtr baseline;
    }
    [DllImport(D, CallingConvention = CC)] static extern Config prism_config_init();
    [DllImport(D, CallingConvention = CC)] static extern IntPtr prism_init(ref Config c);
    [DllImport(D, CallingConvention = CC)] static extern void prism_shutdown(IntPtr ctx);
    [DllImport(D, CallingConvention = CC)] static extern IntPtr prism_registry_create_best(IntPtr ctx);
    [DllImport(D, CallingConvention = CC)] static extern void prism_backend_free(IntPtr b);
    [DllImport(D, CallingConvention = CC)] static extern IntPtr prism_backend_name(IntPtr b);
    [DllImport(D, CallingConvention = CC)] static extern ulong prism_backend_get_features(IntPtr b);
    [DllImport(D, CallingConvention = CC)] static extern int prism_backend_initialize(IntPtr b);
    [DllImport(D, CallingConvention = CC)] static extern int prism_backend_speak(IntPtr b, byte[] text, [MarshalAs(UnmanagedType.I1)] bool interrupt);
    [DllImport(D, CallingConvention = CC)] static extern int prism_backend_output(IntPtr b, byte[] text, [MarshalAs(UnmanagedType.I1)] bool interrupt);
    [DllImport(D, CallingConvention = CC)] static extern int prism_backend_stop(IntPtr b);

    static IntPtr ctx, backend; static ulong features; static DateTime picked; static StreamWriter log;

    static void Log(string s) { try { log.WriteLine(DateTime.Now.ToString("HH:mm:ss ") + s); log.Flush(); } catch { } }

    static bool Pick()
    {
        if (backend != IntPtr.Zero) { prism_backend_free(backend); backend = IntPtr.Zero; }
        picked = DateTime.UtcNow;
        backend = prism_registry_create_best(ctx);
        if (backend == IntPtr.Zero) { Log("No speech backend available"); return false; }
        int e = prism_backend_initialize(backend);
        features = prism_backend_get_features(backend);
        Log("Backend: " + Marshal.PtrToStringAnsi(prism_backend_name(backend)) + " init=" + e + " features=0x" + features.ToString("x"));
        return true;
    }
    static int Say(string text, bool interrupt)
    {
        if (backend == IntPtr.Zero) return -1;
        byte[] b = Encoding.UTF8.GetBytes(text + "\0");
        return (features & (1UL << 5)) != 0 ? prism_backend_output(backend, b, interrupt) : prism_backend_speak(backend, b, interrupt);
    }
    static int Main(string[] args)
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        log = new StreamWriter(Path.Combine(dir, "speech.log"), false, new UTF8Encoding(false));
        try
        {
            Config c = prism_config_init();
            ctx = prism_init(ref c);
            if (ctx == IntPtr.Zero) { Log("prism_init failed, config version " + c.version); return 2; }
            Pick();
            using (StreamReader r = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
            {
                string line; // null once the game exits and the pipe closes
                while ((line = r.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    if (line[0] == 'X') { if (backend != IntPtr.Zero) prism_backend_stop(backend); continue; }
                    string text = line.Substring(1); bool now = line[0] == 'I';
                    if (text.Length == 0) continue;
                    // On a plain speech engine, look again now and then: a screen reader may have started.
                    if ((features & (1UL << 56)) == 0 && (DateTime.UtcNow - picked).TotalSeconds > 10) Pick();
                    int e = Say(text, now);
                    if (e != 0) { Log("speak error " + e + ", choosing backend again"); if (Pick()) { e = Say(text, now); if (e != 0) Log("still failing: " + e); } }
                }
            }
            if (backend != IntPtr.Zero) prism_backend_free(backend);
            prism_shutdown(ctx);
            return 0;
        }
        catch (Exception ex) { Log(ex.ToString()); return 1; }
    }
}
