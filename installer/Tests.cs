using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

internal static class Tests
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("OK " + name);
    }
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
        if (args.Length == 0) return;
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
}
