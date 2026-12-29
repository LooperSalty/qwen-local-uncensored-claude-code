using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

internal sealed class Hardware
{
    [StructLayout(LayoutKind.Sequential)]
    struct Memory { public uint Size, Load; public ulong Total, Available, Page, FreePage, Virtual, FreeVirtual, Extended; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory data);

    internal double Ram, Available;
    internal string Preferred = "CPU";
    internal readonly System.Collections.Generic.Dictionary<string, double> Video =
        new System.Collections.Generic.Dictionary<string, double> {{"CPU",0}, {"NVIDIA",0}, {"AMD",0}};
    internal Hardware()
    {
        var mem = new Memory { Size = (uint)Marshal.SizeOf(typeof(Memory)) };
        if (GlobalMemoryStatusEx(ref mem))
        {
            Ram = mem.Total / (double)Catalog.GiB;
            Available = mem.Available / (double)Catalog.GiB;
        }
        try
        {
            using (var display = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
            foreach (var key in display.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)))
            using (var card = display.OpenSubKey(key))
            {
                string name = (card?.GetValue("DriverDesc") as string ?? "").ToUpperInvariant();
                string vendor = name.Contains("NVIDIA") ? "NVIDIA" : name.Contains("RADEON") ? "AMD" : null;
                if (vendor == null) continue;
                long bytes = card.GetValue("HardwareInformation.qwMemorySize") is long b ? b : 0;
                Video[vendor] = Math.Max(Video[vendor], bytes / (double)Catalog.GiB);
                if (Preferred == "CPU" || Video[vendor] > Video[Preferred]) Preferred = vendor;
            }
        }
        catch (Exception) { /* La sélection manuelle reste disponible. */ }
    }
    internal double Budget(string backend) =>
        Math.Max(0, Math.Min(Ram - 3, Available - 1)) + Math.Max(0, Video[backend] - 1.5);
}

internal sealed class Host : IDisposable
{
    internal readonly Install Plan;
    internal readonly string Log;
    internal string Url { get; private set; }
    Process process;
    StreamWriter writer;
    readonly object gate = new object();
    internal bool Running => process != null && !process.HasExited;
    internal Host(Install plan)
    {
        Plan = plan;
        Log = Path.Combine(plan.Root, "server.log");
    }

    internal string Arguments(int port)
    {
        Model model = Plan.Choice;
        int threads = Math.Max(1, Math.Min(16, Environment.ProcessorCount / 2));
        string weights = "-m \"" + Plan.ModelPath(0) + "\"";
        if (model.IsQwen4) weights += " --lora \"" + Plan.ModelPath(2) + "\" --load-mode mmap --lazy-mode on";
        string device = Plan.Device == "none" ? "--device none -ngl 0" : "--device " + Plan.Device + " --fit on --fit-target 1024";
        return weights + $" --alias {model.Id} --host 127.0.0.1 --port {port} --cors-origins http://127.0.0.1:{port} " +
            $"--no-agent --no-ui-mcp-proxy --webui --jinja -c {model.Context} -np 1 --cache-ram 0 -b 512 -ub 256 -t {threads} " +
            device + " --temp 0.35 --top-k 20 --top-p 0.9 --min-p 0";
    }

    void Record(object sender, DataReceivedEventArgs e)
    {
        if (e.Data != null) lock (gate) writer?.WriteLine(e.Data);
    }

    internal void Start(CancellationToken token)
    {
        var listener = new TcpListener(IPAddress.Loopback, 8099);
        try { listener.Start(); }
        catch (SocketException) { listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); }
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        Url = "http://127.0.0.1:" + port;
        writer = new StreamWriter(Log, false) { AutoFlush = true };
        var info = new ProcessStartInfo(Plan.Server, Arguments(port)) {
            UseShellExecute = false, WorkingDirectory = Plan.Engine, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (string key in info.EnvironmentVariables.Keys.Cast<string>().ToArray())
            if (key.StartsWith("LLAMA_ARG_", StringComparison.OrdinalIgnoreCase)) info.EnvironmentVariables.Remove(key);
        process = Process.Start(info);
        process.OutputDataReceived += Record;
        process.ErrorDataReceived += Record;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        var clock = Stopwatch.StartNew();
        while (Running)
        {
            token.ThrowIfCancellationRequested();
            if (clock.Elapsed.TotalMinutes >= 10) throw new TimeoutException("Chargement trop long. Journal\n" + Log);
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(Url + "/health");
                req.Proxy = null;
                req.Timeout = req.ReadWriteTimeout = 1500;
                req.AllowAutoRedirect = false;
                using (var res = (HttpWebResponse)req.GetResponse())
                    if (res.StatusCode == HttpStatusCode.OK && Running) return;
            }
            catch (WebException ex) { ex.Response?.Dispose(); }
            token.WaitHandle.WaitOne(500);
        }
        throw new Exception("Le serveur s’est arrêté. Essaie un modèle plus petit ou le mode CPU.\nJournal\n" + Log);
    }

    internal void Claude(string project)
    {
        string bin = Environment.ExpandEnvironmentVariables(@"%USERPROFILE%\.local\bin");
        var paths = new[] { bin }.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
        string cli = paths.Where(Path.IsPathRooted).Select(p => Path.Combine(p, "claude.exe")).FirstOrDefault(File.Exists);
        if (cli == null) throw new Exception("Claude Code natif (claude.exe) est facultatif. Installe-le pour utiliser ce bouton.");
        string config = Directory.CreateDirectory(Path.Combine(Plan.Root, "claude-config")).FullName;
        var info = new ProcessStartInfo(cli, "--model " + Plan.Choice.Id) { UseShellExecute = false, WorkingDirectory = project };
        var env = info.EnvironmentVariables;
        env.Remove("ANTHROPIC_API_KEY");
        env.Remove("CLAUDE_CODE_OAUTH_TOKEN");
        env["CLAUDE_CONFIG_DIR"] = config;
        env["ANTHROPIC_BASE_URL"] = Url;
        env["ANTHROPIC_AUTH_TOKEN"] = "local";
        foreach (string tier in new[] { "HAIKU", "SONNET", "OPUS", "FABLE" })
            env["ANTHROPIC_DEFAULT_" + tier + "_MODEL"] = Plan.Choice.Id;
        env["CLAUDE_CODE_SUBAGENT_MODEL"] = Plan.Choice.Id;
        env["CLAUDE_CODE_MAX_CONTEXT_TOKENS"] = Plan.Choice.Context.ToString();
        env["CLAUDE_CODE_MAX_OUTPUT_TOKENS"] = (Plan.Choice.Context / 4).ToString();
        env["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"] = "1";
        env["CLAUDE_CODE_ATTRIBUTION_HEADER"] = "0";
        env["ENABLE_TOOL_SEARCH"] = "false";
        env["API_TIMEOUT_MS"] = "3000000";
        Process.Start(info).Dispose();
    }

    public void Dispose()
    {
        if (process != null)
        {
            try { if (Running) process.Kill(); process.WaitForExit(3000); }
            catch (InvalidOperationException) { }
            process.Dispose();
            process = null;
        }
        lock (gate) { writer?.Dispose(); writer = null; }
    }
}
