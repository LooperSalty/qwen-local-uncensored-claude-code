using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

internal sealed class Asset
{
    internal readonly string Name, Url, Hash;
    internal readonly long Size;
    internal Asset(string url, long size, string hash)
    {
        Url = url;
        Name = url.Substring(url.LastIndexOf('/') + 1);
        Size = size;
        Hash = hash;
    }
}

internal sealed class Model
{
    internal readonly string Id, Title;
    internal readonly int Budget, Context;
    internal readonly Asset[] Files;
    internal readonly string LocalFile;
    readonly long localSize;
    internal bool IsQwen4 => Id == "qwen4-35b-local";
    internal bool SupportsCode => Context >= 8192;
    internal long Size => Files.Length == 0 ? localSize : Files.Sum(f => f.Size);
    internal Model(string file, Model known)
    {
        LocalFile = file;
        localSize = new FileInfo(file).Length;
        Id = known?.Id ?? "local-gguf";
        Title = known?.Title ?? Path.GetFileNameWithoutExtension(file);
        Files = known?.Files ?? Array.Empty<Asset>();
        Context = known?.Context ?? 8192;
        Budget = known?.Budget ?? (int)Math.Ceiling(localSize / (double)Catalog.GiB) + 2;
    }
    internal Model(string id, string title, int budget, int context, params Asset[] files)
    {
        Id = id;
        Title = title;
        Budget = budget;
        Context = context;
        Files = files;
    }
    public override string ToString() => Title + "    ·    " + Catalog.GB(Size);
}

internal static class Catalog
{
    internal const long GiB = 1L << 30;
    internal const string Build = "b13171";
    internal const string Release = "https://github.com/ggml-org/llama.cpp/releases/download/" + Build + "/";
    const string HF = "https://huggingface.co/";
    const string Q4 = HF + "AtomicChat/Qwen4-35B-A3B-Uncensored-GGUF/resolve/dbc6fe05b1d4f517c2a7f166f092b7ff91c844fd/Qwen4-35B-A3B-Uncensored-";
    internal static string GB(long n) => (n / 1e9).ToString("0.00") + " Go";

    internal static Model FromFile(string path)
    {
        string file = Path.GetFullPath(path);
        string name = Path.GetFileName(file);
        if (!name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("mmproj", StringComparison.OrdinalIgnoreCase) ||
            name.IndexOf("lora", StringComparison.OrdinalIgnoreCase) >= 0)
            throw new InvalidDataException("Sélectionne le modèle GGUF principal.");
        using (var stream = File.OpenRead(file))
        using (var reader = new BinaryReader(stream))
            if (stream.Length < 24 || reader.ReadUInt32() != 0x46554747)
                throw new InvalidDataException("En-tête GGUF introuvable.");
        var known = Models.FirstOrDefault(m => m.Files.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
        if (known == null && System.Text.RegularExpressions.Regex.IsMatch(name, @"-\d{5}-of-\d{5}\.gguf$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            throw new InvalidDataException("Pour un modèle hors catalogue, choisis un GGUF en un seul fichier.");
        if (known != null) file = Path.Combine(Path.GetDirectoryName(file), known.Files[0].Name);
        return new Model(file, known);
    }

    static Model Coder(string n, int budget, int context, string rev, long bytes, string hash)
    {
        string url = HF + "Qwen/Qwen2.5-Coder-" + n + "B-Instruct-GGUF/resolve/" + rev +
            "/qwen2.5-coder-" + n + "b-instruct-q4_k_m.gguf";
        return new Model("qwen25-coder-" + n + "b", "Qwen2.5 Coder " + n + "B", budget, context, new Asset(url, bytes, hash));
    }

    // Budget mémoire prudent en Gio, hors réserve Windows. Ordre croissant.
    internal static readonly Model[] Models = {
        Coder("0.5", 1, 2048, "ebb2015119c907b064c512bf053e945850b5875f", 491400064, "1d9614638d18024d0fbb36575a15f1302a3adf044df10345688ec4f6e1c4ff32"),
        Coder("1.5", 3, 4096, "f86cb2c1fa58255f8052cc32aeede1b7482d4361", 1117320768, "cc324af070c2ecbfd324a30884d2f951a7ff756aba85cb811a6ec436933bb046"),
        Coder("3", 5, 8192, "f74adce6aa16316c625447af059dbebe4983757c", 2104932800, "724fb256bec1ff062b2f65e4569e871ad2e95ab2a3989723d1769c54294730b7"),
        Coder("7", 8, 8192, "13fb94bfda8c8cf22497dc57b78f391a9acb426a", 4683073536, "509287f78cb4d4cf6b3843734733b914b2c158e43e22a7f4bf5e963800894d3c"),
        Coder("14", 13, 8192, "d0a692ef765eefbf2fabb130b3cb2e8917e3d225", 8988110272, "c1e659736d89ac1065fb495330fb824d94001974a4bfa78e7270e43476a8d940"),
        new Model("deepseek-v2-lite", "DeepSeek Coder V2 Lite 16B", 15, 8192,
            new Asset(HF + "bartowski/DeepSeek-Coder-V2-Lite-Instruct-GGUF/resolve/8f248fa2072348f77a8bc37754e470de1f61866e/DeepSeek-Coder-V2-Lite-Instruct-Q4_K_M.gguf", 10364416768, "603bd3f8a0281d16571da7c08bd661ee17ff0d1be6fcbd1b42242da257ef0bb8")),
        new Model("devstral-small-2", "Devstral Small 2 · 24B", 20, 16384,
            new Asset(HF + "unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF/resolve/6e458b8add42681bfd023de5eab93637694aaf82/Devstral-Small-2-24B-Instruct-2512-Q4_K_M.gguf", 14334446752, "d14ba9edee1bb4c4996a726deb81e49ae81800a3216f0774634238c380aee496")),
        new Model("qwen3-coder-30b", "Qwen3 Coder 30B · A3B", 24, 16384,
            new Asset(HF + "unsloth/Qwen3-Coder-30B-A3B-Instruct-GGUF/resolve/b17cb02dd882d5b6ab62fc777ad2995f19668350/Qwen3-Coder-30B-A3B-Instruct-Q4_K_M.gguf", 18556689568, "fadc3e5f8d42bf7e894a785b05082e47daee4df26680389817e2093056f088ad")),
        new Model("qwen4-35b-local", "Qwen4 35B · Uncensored + Repair LoRA", 39, 32768,
            new Asset(Q4 + "AD-IQ4_XS-00001-of-00002.gguf", 22629933344, "75b95aff33b71cbe5d90eb971aa3e98864f77eb46bb27321ff096f10f5f51135"),
            new Asset(Q4 + "AD-IQ4_XS-00002-of-00002.gguf", 12800286912, "e9fc67c0527a3c4f3e38f58da39378a276bd32f9b4583968964c75e45ac0b1f4"),
            new Asset(Q4 + "Repair-LoRA.gguf", 4006208, "3b7dcd443e382f838a2e39a8a20d499bee2adf2f1095d1e99e263975618fb1ae")),
        new Model("qwen3-coder-next", "Qwen3 Coder Next 80B · A3B", 57, 32768,
            new Asset(HF + "unsloth/Qwen3-Coder-Next-GGUF/resolve/ce09c67b53bc8739eef83fe67b2f5d293c270632/Qwen3-Coder-Next-Q4_K_M.gguf", 48528320544, "9e6032d2f3b50a60f17ce8bf5a1d85c71af9b53b89c7978020ae7c660f29b090"))
    };

    internal static Asset[] Runtime(string backend)
    {
        const string prefix = Release + "llama-" + Build + "-bin-win-";
        switch (backend)
        {
            case "NVIDIA": return new[] {
                new Asset(prefix + "cuda-13.5-x64.zip", 236039904, "a3dda258640781774c571ad944708a854f8058970c5a64494c8e9af7d13b106a"),
                new Asset(Release + "cudart-llama-bin-win-cuda-13.5-x64.zip", 426314199, "c2bf4cc202bfbaaa7a0b75f5082457c3811326947bb216059b72839d844e9cba") };
            case "AMD": return new[] { new Asset(prefix + "vulkan-x64.zip", 39010051, "71436f810fce3195ce5f90603184cc14da31f5401c60d1624ef8c723ff74a0cd") };
            case "CPU": return new[] { new Asset(prefix + "cpu-x64.zip", 25741203, "5d91f747a77f5418ba825ec7f6b7a51c31fdbada720a51ad6ba3c3982525fbef") };
            default: throw new ArgumentException("Moteur inconnu.");
        }
    }

    internal static Model Installed(Model previous, Func<Model, bool> present)
    {
        if (previous != null && previous.SupportsCode && present(previous)) return previous;
        return Models.FirstOrDefault(m => m.IsQwen4 && present(m)) ??
               Models.LastOrDefault(m => m.SupportsCode && present(m));
    }

    internal static Model Recommend(double budget, Func<Model, bool> fitsDisk) =>
        Models.LastOrDefault(m => m.Budget <= budget && fitsDisk(m));
}
