using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;

internal static class Tests
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("OK " + name);
    }
    [STAThread]
    static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    static void Run(string[] args)
    {
        var hw = new Hardware();
        Console.WriteLine($"{hw.Preferred} {hw.Video[hw.Preferred]:F1} GiB VRAM, {hw.Ram:F1} GiB RAM, {hw.Available:F1} GiB free");
        var models = Catalog.Models;
        var q4 = models.Single(m => m.IsQwen4);
        var assets = models.SelectMany(m => m.Files).Concat(new[] {"AMD","NVIDIA","CPU"}.SelectMany(Catalog.Runtime)).ToArray();
        Check(assets.All(a => a.Size > 0 && Regex.IsMatch(a.Hash, "^[0-9a-f]{64}$") && a.Url.StartsWith("https://") && !a.Url.Contains("/main/")), "manifest");
        Check(assets.Select(a => a.Name).Distinct().Count() == assets.Length, "unique names");
        Check(Catalog.Recommend(0, m => true) == null, "low memory");
        Check(Catalog.Recommend(6, m => true) == models[2], "small RAM");
        Check(Catalog.Recommend(32, m => true).Id == "qwen3-coder-30b", "balanced");
        Check(Catalog.Recommend(44, m => true) == q4, "Qwen4");
        Check(Catalog.Recommend(100, m => m.Size < 2000000000) == models[1], "disk limit");
        Check(Install.SelectDevice("AMD", "Vulkan0: Intel\nVulkan1: AMD Radeon (1024 MiB)\nVulkan2: AMD Radeon (16384 MiB)") == "Vulkan2", "Vulkan");
        Check(Install.SelectDevice("NVIDIA", "CUDA0: NVIDIA GeForce RTX 4070 SUPER (12281 MiB, 11069 MiB free)") == "CUDA0", "CUDA");
        var token = CancellationToken.None;
        var sample = new Install(@"C:\Test space", "NVIDIA", q4, token, (s,n)=>{});
        using (var h = new Host(sample)) Check(h.Arguments(1234).Contains("--lora \"") && h.Arguments(1234).Contains("--host 127.0.0.1"), "LoRA and loopback");
        Check(models.Count(m => m.SupportsCode) == 8 && !models[1].SupportsCode && models[2].SupportsCode, "coding context");
        Check(Catalog.Installed(models[3], m => true) == models[3], "keep installed selection");
        Check(Catalog.Installed(null, m => m == models[3]) == models[3], "detect existing model without settings");
        Check(Catalog.Installed(models[0], m => m == models[0]) == null, "skip web-only models");
        WithTempFolder(home => {
            string path = Path.Combine(home, "My local model.gguf");
            File.WriteAllBytes(path, new byte[32]);
            try { Catalog.FromFile(path); throw new Exception("invalid file accepted"); }
            catch (InvalidDataException) { Check(true, "reject invalid GGUF"); }
            byte[] data = Encoding.ASCII.GetBytes("GGUF" + new string('x', 32));
            File.WriteAllBytes(path, data);
            var local = new Install(home, "CPU", Catalog.FromFile(path), token, (s,n)=>{});
            local.VerifyExisting();
            Check(local.ModelPath(0) == path && File.ReadAllBytes(path).SequenceEqual(data) &&
                local.Missing() == Catalog.Runtime("CPU").Sum(a => a.Size), "reuse external GGUF without copying");
            var known = new Model("test", "test", 1, 8192, new Asset("https://example.org/model.gguf", 3,
                "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"));
            var plan = new Install(home, "CPU", known, token, (s,n)=>{});
            Directory.CreateDirectory(plan.Models);
            File.WriteAllText(plan.ModelPath(0) + ".part", "abc");
            Check(!plan.HasWeights, "partial download is not an installation");
            File.WriteAllText(plan.ModelPath(0), "abc");
            plan.VerifyExisting();
            File.WriteAllText(plan.ModelPath(0), "bad");
            try { plan.VerifyExisting(); throw new Exception("invalid weights accepted"); }
            catch (InvalidDataException) { Check(File.ReadAllText(plan.ModelPath(0)) == "bad", "preserve corrupt file without fetching"); }
        });
        Check(new[] {"portable_server.py", "server.py", "LICENSE"}.All(
            name => typeof(Harness).Assembly.GetManifestResourceInfo(name) != null), "embedded harness");
        WithTempFolder(home => {
            string desktop = Directory.CreateDirectory(Path.Combine(home, "Test Desktop")).FullName;
            string source = typeof(Tests).Assembly.Location;
            Harness.InstallShortcut(home, desktop, source);
            string installed = Path.Combine(home, "QwenLocal.exe");
            Harness.InstallShortcut(home, desktop, installed);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            dynamic link = shell.CreateShortcut(Path.Combine(desktop, "Code with Local AI.lnk"));
            Check(File.Exists(installed) && link.TargetPath == installed && link.Arguments == "--code" &&
                link.WorkingDirectory == home, "persistent English desktop shortcut");
        });
        if (args.Length == 0) return;
        if (args[0] == "harness")
        {
            WithTempFolder(home => TestHarness(home, args[1], models.Single(m => m.Id == args[2])));
            return;
        }
        if (args[0] == "list") { foreach (var a in assets) Console.WriteLine(a.Url + " " + a.Size + " " + a.Hash); return; }
        string root = Path.GetFullPath(args[0]);
        var plan = new Install(root, args[1], args.Length > 2 && args[2] == "q4" ? q4 : models[0], token, (s,n) => {if(n == 0 || n == 100) Console.WriteLine(s);});
        if (args.Length > 2 && args[2] == "resume")
        {
            var a = new Asset("http://127.0.0.1:19092/sample", 3, "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
            File.WriteAllText(Path.Combine(root,"sample.part"),"a");
            var file = plan.Fetch(root, a);
            Check(File.ReadAllText(file) == "abc", "HTTP resume");
            File.Delete(file);
            File.WriteAllText(file + ".part","bad");
            try { plan.Fetch(root, a); throw new Exception("corrupt accepted"); }
            catch (InvalidDataException) { Check(!File.Exists(file) && !File.Exists(file + ".part"), "reject corrupt"); }
            return;
        }
        plan.Prepare();
        Check(plan.Installed && plan.Missing() == 0, "install " + plan.Device);
        using (var h = new Host(plan))
        {
            h.Start(token);
            Console.WriteLine(h.Url);
            using (var client = new WebClient { Proxy = null, Encoding = Encoding.UTF8 })
            {
                client.Headers["Content-Type"] = "application/json";
                var answer = client.UploadString(h.Url + "/v1/chat/completions",
                    "{\"model\":\"" + plan.Choice.Id + "\",\"temperature\":0,\"max_tokens\":48,\"messages\":[{\"role\":\"user\",\"content\":\"Write a Python function add(a,b) to return their sum. Only code.\"}]}");
                Console.WriteLine(answer.Substring(0, Math.Min(500, answer.Length)));
                Check(answer.Contains("choices"), "inference");
                var web = (HttpWebRequest)WebRequest.Create(h.Url + "/");
                web.Proxy = null;
                web.AutomaticDecompression = DecompressionMethods.GZip;
                using (var response = web.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                    Check(reader.ReadToEnd().Contains("<html"), "Web UI");
            }
        }
    }

    static void WithTempFolder(Action<string> test)
    {
        string home = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Qwen Local " + Guid.NewGuid())).FullName;
        try { test(home); }
        finally { Directory.Delete(home, true); }
    }

    static void TestHarness(string home, string backend, Model model)
    {
        var uri = new Uri(backend);
        Check(uri.IsLoopback && uri.Scheme == "http", "local backend");
        var token = CancellationToken.None;
        string project = Directory.CreateDirectory(Path.Combine(home, "Test project")).FullName;
        using (var harness = new Harness(home, model))
        {
            harness.Prepare(token, (s,n) => Console.WriteLine(s));
            harness.Start(backend, token);
            using (var client = new WebClient { Proxy = null })
            {
                string health = client.DownloadString(harness.Url + "/health");
                Check(health.Contains(model.Id) && health.Contains(backend) && health.Contains("\"llama_server_up\": true"), "proxy health");
            }
            var cli = harness.Claude(project);
            var env = cli.EnvironmentVariables;
            Check(env["ANTHROPIC_BASE_URL"] == harness.Url && env["ANTHROPIC_API_KEY"] == null &&
                env["CLAUDE_CODE_OAUTH_TOKEN"] == null && env["ANTHROPIC_MODEL"] == model.Id &&
                env["CLAUDE_CODE_MAX_CONTEXT_TOKENS"] == model.Context.ToString() &&
                cli.WorkingDirectory == project && !cli.Arguments.Contains("bypass"), "isolated Claude Code");
            string marker = "LOCAL-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            File.WriteAllText(Path.Combine(project, "sample.txt"), marker);
            cli.Arguments += " --no-session-persistence --max-turns 3 --tools Read --allowedTools Read -p \"Use the Read tool to read sample.txt in the current directory and reply with its exact contents.\"";
            cli.CreateNoWindow = cli.RedirectStandardOutput = cli.RedirectStandardError = cli.RedirectStandardInput = true;
            using (var p = Process.Start(cli))
            {
                p.StandardInput.Close();
                var output = p.StandardOutput.ReadToEndAsync();
                var errors = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(180000)) { p.Kill(); throw new TimeoutException("Claude Code"); }
                Console.WriteLine(output.Result + errors.Result);
                Check(p.ExitCode == 0 && output.Result.Contains(marker), "Claude Code local Read tool");
            }
        }
    }
}
