using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Diagnostics;
using System.Text.RegularExpressions;

internal sealed class Install
{
    internal readonly string Root, Engine, Models, Backend;
    internal readonly Model Choice;
    internal string Server => Path.Combine(Engine, "llama-server.exe");
    internal string ModelPath(int i) => Choice.Files.Length == 0 ? Choice.LocalFile : Path.Combine(Models, Choice.Files[i].Name);
    internal bool HasWeights => Choice.Files.Length == 0 ? File.Exists(Choice.LocalFile) :
        Choice.Files.All(f => Length(Path.Combine(Models, f.Name)) == f.Size);
    internal string Device = "none";
    internal bool Installed => File.Exists(Server) && File.Exists(Path.Combine(Engine, "ready"));
    readonly CancellationToken cancel;
    readonly Action<string, int> status;

    public Install(string root, string backend, Model choice, CancellationToken token, Action<string,int> progress, string savedModels = null)
    {
        Root = root;
        Backend = backend;
        Choice = choice;
        cancel = token;
        status = progress;
        Engine = Path.Combine(root, Catalog.Build + "-" + backend);
        if (choice.LocalFile != null)
        {
            Models = Path.GetDirectoryName(choice.LocalFile);
            return;
        }
        Models = Path.Combine(root, "models", choice.Id);
        if (!choice.IsQwen4) return;
        // Réutiliser les poids existants sans modifier l'installation PowerShell.
        foreach (string dir in new[] {
            Models,
            string.IsNullOrWhiteSpace(savedModels) ? Models : savedModels,
            Environment.ExpandEnvironmentVariables(@"%USERPROFILE%\AI\qwen4-local\model"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "qwen4-local", "model") })
            if (choice.Files.All(f => Length(Path.Combine(dir, f.Name)) == f.Size)) { Models = dir; break; }
    }

    static long Length(string file) { var info = new FileInfo(file); return info.Exists ? info.Length : 0; }

    internal long Missing()
    {
        long bytes = Installed ? 0 : Catalog.Runtime(Backend).Sum(a => Remaining(Root, a));
        return bytes + Choice.Files.Sum(a => Remaining(Models, a));
    }
    static long Remaining(string dir, Asset a)
    {
        string path = Path.Combine(dir, a.Name);
        if (Length(path) == a.Size) return 0;
        long part = Length(path + ".part");
        return part > a.Size ? a.Size : a.Size - part;
    }
    internal long Required => Missing() + Catalog.GiB + (Installed ? 0 : Backend == "NVIDIA" ? 2 * Catalog.GiB : Catalog.GiB / 3);

    bool Verify(string path, Asset a)
    {
        if (Length(path) != a.Size) return false;
        using (var file = File.OpenRead(path))
        using (var hash = new SHA256Cng())
        {
            var buf = new byte[1024 * 1024];
            int n, last = -1;
            while ((n = file.Read(buf, 0, buf.Length)) > 0)
            {
                cancel.ThrowIfCancellationRequested();
                hash.TransformBlock(buf, 0, n, null, 0);
                int p = (int)(100 * file.Position / a.Size);
                if (p != last) status("Vérification SHA-256 · " + a.Name, last = p);
            }
            hash.TransformFinalBlock(buf, 0, 0);
            return BitConverter.ToString(hash.Hash).Replace("-", "").ToLowerInvariant() == a.Hash;
        }
    }

    void Transfer(Asset a, string part)
    {
        long start = Length(part);
        var req = (HttpWebRequest)WebRequest.Create(a.Url);
        req.UserAgent = "QwenLocal/1.2";
        req.Timeout = req.ReadWriteTimeout = 45000;
        if (start > 0) req.AddRange(start);
        using (cancel.Register(req.Abort))
        using (var res = (HttpWebResponse)req.GetResponse())
        {
            if (res.StatusCode == HttpStatusCode.OK) start = 0;
            else if (res.StatusCode != HttpStatusCode.PartialContent ||
                res.Headers["Content-Range"] != $"bytes {start}-{a.Size - 1}/{a.Size}")
                throw new IOException("Réponse de reprise incorrecte.");
            if (res.ContentLength >= 0 && res.ContentLength != a.Size - start)
                throw new IOException("Taille inattendue pour " + a.Name);
            using (var src = res.GetResponseStream())
            using (var dst = new FileStream(part, start == 0 ? FileMode.Create : FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                var timer = Stopwatch.StartNew();
                byte[] buf = new byte[256 * 1024];
                int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (dst.Position + n > a.Size) throw new IOException("Fichier trop volumineux.");
                    dst.Write(buf, 0, n);
                    if (timer.ElapsedMilliseconds >= 180 || dst.Position == a.Size)
                    {
                        status(a.Name + "   " + Catalog.GB(dst.Position) + " / " + Catalog.GB(a.Size), (int)(dst.Position * 100 / a.Size));
                        timer.Restart();
                    }
                }
                if (dst.Position != a.Size) throw new IOException("Téléchargement interrompu.");
            }
        }
    }

    internal string Fetch(string dir, Asset a)
    {
        string path = Path.Combine(dir, a.Name), part = path + ".part";
        if (File.Exists(path))
        {
            if (Verify(path, a)) return path;
            throw new InvalidDataException("Fichier existant différent. Déplace-le ou change de dossier.\n" + path);
        }
        if (Length(part) > a.Size) File.Delete(part);
        for (int attempt = 1; Length(part) < a.Size; attempt++)
        {
            cancel.ThrowIfCancellationRequested();
            status("Connexion · " + a.Name, 0);
            try { Transfer(a, part); }
            catch (Exception ex) when (ex is IOException || ex is WebException)
            {
                cancel.ThrowIfCancellationRequested();
                if (attempt >= 3) throw new IOException(a.Name + "\n" + ex.Message);
                status("Connexion interrompue, reprise en cours…", 0);
                cancel.WaitHandle.WaitOne(1500 * attempt);
            }
        }
        if (!Verify(part, a))
        {
            File.Delete(part);
            throw new InvalidDataException("SHA-256 incorrect. Relance le téléchargement de " + a.Name);
        }
        File.Move(part, path);
        return path;
    }

    internal void PrepareEngine()
    {
        Directory.CreateDirectory(Root);
        if (Installed) return;
        var zips = Catalog.Runtime(Backend).Select(a => Fetch(Root, a)).ToArray();
        string stage = Engine + "-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try
        {
            status("Installation de llama.cpp · " + Backend, 0);
            foreach (string path in zips)
                using (var zip = ZipFile.OpenRead(path))
                    foreach (var item in zip.Entries)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (item.Name == "" || item.Name != Path.GetFileName(item.Name) || item.Name.Contains(":")) continue;
                        if (item.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || item.Name == "llama-server.exe" || item.Name.StartsWith("LICENSE"))
                            item.ExtractToFile(Path.Combine(stage, item.Name), true);
                    }
            if (!File.Exists(Path.Combine(stage, "llama-server.exe"))) throw new InvalidDataException("Serveur absent de l’archive.");
            File.WriteAllText(Path.Combine(stage, "ready"), Catalog.Build);
            if (Directory.Exists(Engine)) Directory.Move(Engine, stage + ".old");
            Directory.Move(stage, Engine);
            foreach (string path in zips) File.Delete(path);
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }

    internal static string SelectDevice(string backend, string devices)
    {
        if (backend == "CPU") return "none";
        string pattern = backend == "AMD" ? @"(Vulkan\d+):[^\r\n]*(?:AMD|Radeon)[^\r\n]*" : @"(CUDA\d+):[^\r\n]*NVIDIA[^\r\n]*";
        var match = Regex.Matches(devices, pattern, RegexOptions.IgnoreCase).Cast<Match>()
            .OrderByDescending(m => {
                int mb;
                return int.TryParse(Regex.Match(m.Value, @"(\d+) MiB").Groups[1].Value, out mb) ? mb : 0;
            }).FirstOrDefault();
        if (match == null) throw new InvalidOperationException("Aucune carte " + backend + " compatible détectée par llama.cpp. Mets à jour le pilote ou choisis CPU.");
        return match.Groups[1].Value;
    }

    internal void VerifyExisting()
    {
        cancel.ThrowIfCancellationRequested();
        if (!HasWeights) throw new InvalidDataException("Poids absents ou incomplets. Vérifie le dossier du modèle.");
        if (Choice.Files.Length == 0) Catalog.FromFile(Choice.LocalFile);
        foreach (var a in Choice.Files)
            if (!Verify(Path.Combine(Models, a.Name), a))
                throw new InvalidDataException("SHA-256 incorrect. Fichier conservé sans modification.\n" + a.Name);
    }

    internal void Prepare()
    {
        if (Choice.LocalFile != null) VerifyExisting();
        if (new DriveInfo(Path.GetPathRoot(Root)).AvailableFreeSpace < Required)
            throw new IOException("Espace disque insuffisant. Prévoir " + Catalog.GB(Required) + " libres.");
        PrepareEngine();
        status("Détection du périphérique · " + Backend, 0);
        // b13171 peut quitter avant d'avoir écrit la liste dans une sortie redirigée.
        for (int attempt = 0; ; attempt++)
        using (var probe = Process.Start(new ProcessStartInfo(Server, "--list-devices") {
            WorkingDirectory = Engine, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true }))
        {
            var output = probe.StandardOutput.ReadToEndAsync();
            var errors = probe.StandardError.ReadToEndAsync();
            if (!probe.WaitForExit(30000)) { probe.Kill(); throw new TimeoutException("Pilote sans réponse."); }
            if (probe.ExitCode != 0) throw new Exception("Échec du moteur. Vérifie le pilote et le runtime Visual C++ x64.\n" + errors.Result);
            cancel.ThrowIfCancellationRequested();
            if (Backend != "CPU" && string.IsNullOrWhiteSpace(output.Result) && attempt < 11) continue;
            Device = SelectDevice(Backend, output.Result + "\n" + errors.Result);
            break;
        }
        cancel.ThrowIfCancellationRequested();
        if (Choice.LocalFile != null) return;
        Directory.CreateDirectory(Models);
        foreach (var a in Choice.Files) Fetch(Models, a);
    }
}
