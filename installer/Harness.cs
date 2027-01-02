using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

internal sealed class Harness : IDisposable
{
    internal const string Shortcut = "Code with Local AI";
    readonly string folder;
    readonly Model model;
    string python, claude;
    Process proxy;
    internal string Url { get; private set; }
    internal bool Running => proxy != null && !proxy.HasExited;

    internal Harness(string home, Model model)
    {
        if (!model.SupportsCode) throw new ArgumentException("Claude Code nécessite au moins 8 192 tokens.");
        this.model = model;
        folder = Path.Combine(home, "harness");
    }

    static string Find(string name)
    {
        var dirs = new[] {
            @"%USERPROFILE%\.local\bin", @"%LOCALAPPDATA%\Microsoft\WinGet\Links",
            @"%LOCALAPPDATA%\Programs\Python\Python312", @"%ProgramFiles%\Python312"
        }.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
        foreach (var dir in dirs)
        {
            string path = Environment.ExpandEnvironmentVariables(dir.Trim(' ', '"'));
            if (!Path.IsPathRooted(path) || path.EndsWith(@"\WindowsApps", StringComparison.OrdinalIgnoreCase)) continue;
            string file = Path.Combine(path, name);
            if (!File.Exists(file)) continue;
            if (name == "python.exe")
            {
                var v = FileVersionInfo.GetVersionInfo(file);
                if (v.FileMajorPart != 3 || v.FileMinorPart < 10) continue;
            }
            return file;
        }
        return null;
    }

    static string Require(string name, string package, CancellationToken token, Action<string,int> status)
    {
        token.ThrowIfCancellationRequested();
        string file = Find(name);
        if (file != null) return file;
        string winget = Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Microsoft\WindowsApps\winget.exe");
        string help = "Installe " + package + " avec WinGet, puis relance Qwen Local.";
        if (!File.Exists(winget)) throw new FileNotFoundException("WinGet introuvable. " + help);
        status("Installation via WinGet · " + package, 0);
        using (var p = Process.Start(new ProcessStartInfo(winget,
            "install --exact --id " + package + " --source winget --silent --disable-interactivity --accept-package-agreements --accept-source-agreements") {
            UseShellExecute = false, CreateNoWindow = true }))
        {
            while (!p.WaitForExit(300))
                if (token.IsCancellationRequested)
                {
                    if (!p.HasExited) p.Kill();
                    token.ThrowIfCancellationRequested();
                }
            return Find(name) ?? throw new IOException($"WinGet (0x{p.ExitCode:X8}). " + help);
        }
    }

    internal void Prepare(CancellationToken token, Action<string,int> status)
    {
        python = Require("python.exe", "Python.Python.3.12", token, status);
        claude = Require("claude.exe", "Anthropic.ClaudeCode", token, status);
        status("Installation du harnais Claude Code Local…", 0);
        foreach (string relative in new[] { @"portable\portable_server.py", @"proxy\server.py", "LICENSE" })
        {
            string path = Path.Combine(folder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var src = Assembly.GetExecutingAssembly().GetManifestResourceStream(Path.GetFileName(path)))
            using (var dst = File.Create(path)) src.CopyTo(dst);
        }
    }

    internal static void InstallShortcut(string home, string desktop, string source)
    {
        Directory.CreateDirectory(home);
        string target = Path.Combine(home, "QwenLocal.exe");
        if (!string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
        {
            string tmp = target + ".tmp";
            File.Copy(source, tmp, true);
            if (File.Exists(target)) File.Replace(tmp, target, null);
            else File.Move(tmp, target);
        }
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        dynamic link = shell.CreateShortcut(Path.Combine(desktop, Shortcut + ".lnk"));
        link.TargetPath = target;
        link.WorkingDirectory = home;
        link.Arguments = "--code";
        link.Description = "Choose a project and code with a local AI model in Claude Code";
        link.IconLocation = target + ",0";
        link.Save();
    }

    static ProcessStartInfo LocalProcess(string exe, string args, string directory)
    {
        var info = new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = directory };
        var env = info.EnvironmentVariables;
        foreach (string key in env.Keys.Cast<string>().ToArray())
            if (key.StartsWith("ANTHROPIC_", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("CLAUDE_", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("CCL_", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("CLAUDECODE", StringComparison.OrdinalIgnoreCase)) env.Remove(key);
        env["NO_PROXY"] = "127.0.0.1,localhost,::1";
        return info;
    }

    internal void Start(string backend, CancellationToken token)
    {
        var info = LocalProcess(python, @"-I -S -B -u portable\portable_server.py", folder);
        info.CreateNoWindow = info.RedirectStandardOutput = info.RedirectStandardError = true;
        var env = info.EnvironmentVariables;
        env["LLAMA_SERVER_URL"] = backend;
        env["CCL_MODEL_NAME"] = model.Id;
        env["CCL_PORT"] = "0";
        env["CCL_CONTEXT_LENGTH"] = model.Context.ToString();
        env["CCL_MAX_TOKENS"] = "2048";
        env["CCL_CODE_MODE"] = "1";
        var ready = new TaskCompletionSource<int>();
        string error = null;
        proxy = Process.Start(info);
        proxy.OutputDataReceived += (s,e) => {
            const string prefix = "CCL_READY=";
            if (e.Data != null && e.Data.StartsWith(prefix) && int.TryParse(e.Data.Substring(prefix.Length), out int port))
                ready.TrySetResult(port);
        };
        // Drain output without saving model replies or project data to disk.
        proxy.ErrorDataReceived += (s,e) => { if (e.Data != null) error = e.Data; };
        proxy.BeginOutputReadLine();
        proxy.BeginErrorReadLine();
        var timer = Stopwatch.StartNew();
        while (!ready.Task.Wait(100, token))
        {
            if (!Running) { proxy.WaitForExit(); throw new IOException("Échec du harnais Claude Code.\n" + error); }
            if (timer.Elapsed.TotalSeconds > 30) throw new TimeoutException("Le harnais Claude Code ne répond pas.");
        }
        Url = "http://127.0.0.1:" + ready.Task.Result;
    }

    internal ProcessStartInfo Claude(string project)
    {
        if (!Running || Url == null) throw new InvalidOperationException("Le harnais est arrêté.");
        var info = LocalProcess(claude, "--bare --setting-sources \"\" --model " + model.Id, project);
        var env = info.EnvironmentVariables;
        env["CLAUDE_CONFIG_DIR"] = Directory.CreateDirectory(Path.Combine(folder, "claude-config")).FullName;
        env["ANTHROPIC_BASE_URL"] = Url;
        env["ANTHROPIC_AUTH_TOKEN"] = "local";
        env["ANTHROPIC_MODEL"] = model.Id;
        foreach (string tier in new[] { "HAIKU", "SONNET", "OPUS", "FABLE" })
            env["ANTHROPIC_DEFAULT_" + tier + "_MODEL"] = model.Id;
        env["CLAUDE_CODE_SUBAGENT_MODEL"] = model.Id;
        env["CLAUDE_CODE_MAX_CONTEXT_TOKENS"] = model.Context.ToString();
        env["CLAUDE_CODE_MAX_OUTPUT_TOKENS"] = "2048";
        env["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"] = "1";
        env["CLAUDE_CODE_ATTRIBUTION_HEADER"] = "0";
        env["ENABLE_TOOL_SEARCH"] = "false";
        env["API_TIMEOUT_MS"] = "3000000";
        return info;
    }

    public void Dispose()
    {
        if (proxy == null) return;
        try { if (Running) proxy.Kill(); proxy.WaitForExit(3000); }
        catch (InvalidOperationException) { }
        proxy.Dispose();
        proxy = null;
    }
}
