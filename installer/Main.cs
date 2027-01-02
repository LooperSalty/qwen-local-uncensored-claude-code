using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Diagnostics;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("Qwen Local")]
[assembly: AssemblyDescription("Installation et lancement de modèles de code sur Windows")]
[assembly: AssemblyVersion("1.2.0.0")]

internal sealed class MainWindow : Form
{
    readonly ComboBox gpu = new ComboBox(), models = new ComboBox();
    readonly Label machine, details, message, folder, hint;
    readonly Button go, browse, stop, claude, recommend, existing, update;
    readonly ProgressBar bar = new ProgressBar();
    readonly Color accent = Color.FromArgb(0, 98, 91);
    readonly Color ink = Color.FromArgb(24, 39, 57);
    readonly string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QwenLocal");
    readonly System.Windows.Forms.Timer monitor = new System.Windows.Forms.Timer { Interval = 1800 };
    Hardware hw = new Hardware();
    CancellationTokenSource work;
    Host host;
    Harness harness;
    string root, savedModels;
    string CodingSettings => Path.Combine(home, "coding.txt");
    bool closing;
    string Backend => new[] { "NVIDIA", "AMD", "CPU" }[gpu.SelectedIndex];
    Model Choice => (Model)models.SelectedItem;
    string Settings => Path.Combine(home, "selection.txt");

    [STAThread]
    static int Main(string[] args)
    {
        using (var mutex = new Mutex(true, @"Local\QwenLocalLauncher", out bool first))
        {
            if (!first) { MessageBox.Show("Qwen Local est déjà ouvert."); return 1; }
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool installOnly = args.Contains("--install-code");
            try
            {
                using (var window = new MainWindow(args.Contains("--code"), installOnly,
                    installOnly && args.Length == 2 ? args[1] : null))
                {
                    if (installOnly) window.InstallCode();
                    else Application.Run(window);
                }
                return 0;
            }
            catch (Exception ex)
            {
                if (!installOnly) MessageBox.Show(ex.Message, "Qwen Local");
                else Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }
    }

    T Place<T>(T c, int x, int y, int w, int h) where T : Control
    {
        c.SetBounds(x, y, w, h);
        Controls.Add(c);
        return c;
    }
    Label TextAt(string text, int y, int h = 25, int x = 28, int w = 584, bool bold = false)
    {
        return Place(new Label { Text = text, AutoEllipsis = true, UseMnemonic = false,
            Font = new Font("Segoe UI", 10, bold ? FontStyle.Bold : FontStyle.Regular) }, x, y, w, h);
    }
    Button ActionAt(string title, int x, int y, int w, EventHandler handler, bool primary = false)
    {
        var b = Place(new Button { Text = title, FlatStyle = FlatStyle.Flat, BackColor = primary ? accent : Color.White,
            ForeColor = primary ? Color.White : ink, Cursor = Cursors.Hand, UseVisualStyleBackColor = false },
            x, y, w, primary ? 43 : 35);
        b.FlatAppearance.BorderColor = primary ? accent : Color.FromArgb(195, 207, 213);
        b.Click += handler;
        return b;
    }

    internal MainWindow(bool code, bool installOnly, string localFile)
    {
        Text = "Qwen Local   /   Modèles de code";
        Font = new Font("Segoe UI", 10);
        BackColor = Color.FromArgb(246, 249, 249);
        ForeColor = ink;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 598);
        TextAt("Qwen Local", 17, 43).Font = new Font("Segoe UI Semibold", 21);
        machine = TextAt("", 65);
        machine.ForeColor = accent;
        TextAt("Accélération", 104, 24, 28, 180, true);
        TextAt("Modèle de code", 104, 24, 228, 380, true);
        gpu.DropDownStyle = models.DropDownStyle = ComboBoxStyle.DropDownList;
        gpu.Items.AddRange(new[] { "NVIDIA · CUDA", "AMD · Vulkan", "CPU uniquement" });
        models.Items.AddRange(Catalog.Models);
        Place(gpu, 28, 130, 186, 30);
        Place(models, 228, 130, 384, 30);
        models.DropDownWidth = 460;
        recommend = ActionAt("Choix automatique", 28, 175, 186, (s,e) => AutoSelect());
        details = TextAt("", 172, 65, 228, 384);
        TextAt("Dossier d’installation", 244, 24, 28, 400, true);
        folder = TextAt("", 272, 44, 28, 453);
        browse = ActionAt("Parcourir…", 490, 256, 122, (s,e) => {
            using (var dialog = new FolderBrowserDialog { Description = "Un sous-dossier QwenLocal sera créé.", SelectedPath = root })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                root = dialog.SelectedPath;
                if (!Path.GetFileName(root).Equals("QwenLocal", StringComparison.OrdinalIgnoreCase)) root = Path.Combine(root, "QwenLocal");
                if (Choice.LocalFile != null) Describe();
                else SelectInstalledOrAuto(null);
            }
        });
        message = TextAt("", 328, 51);
        Place(bar, 28, 383, 584, 9);
        claude = ActionAt("Coder avec Claude Code", 28, 414, 286, Launch, true);
        go = ActionAt("Discussion web", 327, 418, 150, Launch);
        stop = ActionAt("Arrêter", 490, 418, 122, (s,e) => {
            if (work != null) { work.Cancel(); stop.Enabled = false; message.Text = "Arrêt en cours…"; }
            else ResetHost();
        });
        existing = ActionAt("Choisir un fichier GGUF…", 28, 471, 245, (s,e) => {
            using (var dialog = new OpenFileDialog { Filter = "Modèle GGUF|*.gguf", CheckFileExists = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try { SelectFile(dialog.FileName); }
                catch (Exception ex) { Alert(ex.Message); }
            }
        });
        update = ActionAt("Mettre à jour le harnais Claude Code", 285, 471, 327, Launch);
        hint = TextAt("", 523, 67);
        hint.ForeColor = Color.DimGray;
        stop.Enabled = claude.Enabled = false;
        root = home;
        string[] last = Array.Empty<string>();
        try
        {
            string file = (code || installOnly || !File.Exists(Settings)) && File.Exists(CodingSettings) ? CodingSettings : Settings;
            if (File.Exists(file)) last = File.ReadAllLines(file);
            if (File.Exists(CodingSettings)) savedModels = File.ReadAllLines(CodingSettings).ElementAtOrDefault(3);
        }
        catch (IOException) { }
        if (last.Length >= 3 && Directory.Exists(last[0])) root = last[0];
        string backend = last.Length >= 3 ? last[1] : hw.Preferred;
        gpu.SelectedIndex = backend == "NVIDIA" ? 0 : backend == "AMD" ? 1 : 2;
        var previous = Catalog.Models.FirstOrDefault(m => last.Length >= 3 && m.Id == last[2]);
        if (localFile != null) SelectFile(localFile);
        else if (last.Length >= 5 && !string.IsNullOrWhiteSpace(last[4]))
        {
            try { SelectFile(last[4]); }
            catch (Exception ex)
            {
                if (installOnly) throw;
                Alert("Modèle enregistré indisponible. Choisis à nouveau ton GGUF.\n" + ex.Message);
                code = false;
                AutoSelect();
            }
        }
        else SelectInstalledOrAuto(previous);
        gpu.SelectedIndexChanged += (s,e) => {
            if (Choice.LocalFile != null || Plan(Choice).HasWeights) Describe();
            else AutoSelect();
        };
        models.SelectedIndexChanged += (s,e) => Describe();
        monitor.Tick += (s,e) => {
            if (harness != null && !harness.Running) { ResetHost(); message.Text = "Le harnais Claude Code s’est arrêté."; }
            else if (host != null && !host.Running) { ResetHost(); message.Text = "Serveur arrêté. Consulte server.log dans le dossier d’installation."; }
        };
        FormClosing += (s,e) => {
            if (work != null) { closing = true; work.Cancel(); e.Cancel = true; }
            else { monitor.Stop(); harness?.Dispose(); host?.Dispose(); }
        };
        Describe();
        if (code && claude.Enabled && Plan(Choice).Missing() == 0)
            Shown += (s,e) => claude.PerformClick();
    }

    Install Plan(Model m) => new Install(root, Backend, m, CancellationToken.None, null, savedModels);
    void SelectFile(string path)
    {
        Model local = Catalog.FromFile(path);
        if (models.Items.Count > Catalog.Models.Length) models.Items.RemoveAt(Catalog.Models.Length);
        models.SelectedIndex = models.Items.Add(local);
    }

    void SelectInstalledOrAuto(Model previous)
    {
        Model installed = Catalog.Installed(previous, m => Plan(m).HasWeights);
        if (installed != null) models.SelectedItem = installed;
        else if (previous != null) models.SelectedItem = previous;
        else AutoSelect();
        Describe();
    }

    long Free => new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace;
    void AutoSelect()
    {
        hw = new Hardware();
        try
        {
            long free = Free;
            models.SelectedItem = Catalog.Recommend(hw.Budget(Backend), m => Plan(m).Required <= free) ?? Catalog.Models[0];
        }
        catch (Exception) { models.SelectedIndex = 0; }
        Describe();
    }

    void Describe()
    {
        if (Choice == null) return;
        folder.Text = root;
        bar.Value = 0;
        try
        {
            var plan = Plan(Choice);
            long free = Free;
            machine.Text = $"RAM libre {hw.Available:F1} / {hw.Ram:F1} Gio     ·     VRAM {hw.Video[Backend]:F1} Gio     ·     Disque libre {Catalog.GB(free)}";
            bool tight = Choice.Budget > hw.Budget(Backend);
            details.Text = $"Contexte {Choice.Context:N0} tokens  ·  Budget {Choice.Budget} Gio\n" +
                (tight ? "Mémoire disponible limitée. Ralentissements ou échec possibles." : "Compatible selon la mémoire estimée.");
            details.ForeColor = tight ? Color.SaddleBrown : ink;
            go.Enabled = free >= plan.Required && (Choice.LocalFile == null || plan.HasWeights);
            update.Enabled = Choice.SupportsCode && plan.HasWeights && (plan.Installed || free >= plan.Required);
            long missing = plan.Missing();
            claude.Enabled = go.Enabled && Choice.SupportsCode;
            claude.Text = missing > 0 ? "Installer et coder avec Claude Code" : "Coder avec Claude Code";
            hint.Text = update.Enabled
                ? "Modèle détecté. La mise à jour configure le terminal Claude Code et le raccourci « Code with Local AI » sans retélécharger les poids."
                : Choice.SupportsCode
                ? "Claude Code installe le harnais et crée le raccourci « Code with Local AI ».\nWinGet installe Python et Claude Code si nécessaire."
                : "Ce modèle est réservé à la discussion web. Pour coder avec Claude Code, choisis un modèle avec au moins 8 192 tokens.";
            message.Text = Choice.LocalFile != null && !plan.HasWeights ? "Poids absents ou incomplets. Vérifie le dossier du modèle." :
                !go.Enabled ? "Espace insuffisant. Il faut " + Catalog.GB(plan.Required) + " libres." :
                (missing > 0 ? "À télécharger avec le moteur · " + Catalog.GB(missing) : "Tous les fichiers sont présents.") +
                (Choice.LocalFile != null ? "\nGGUF local · " + Choice.LocalFile :
                plan.Models.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) ? "\nSource · Hugging Face et GitHub" : "\nPoids réutilisés depuis " + plan.Models);
        }
        catch (Exception ex) { go.Enabled = claude.Enabled = update.Enabled = false; message.Text = ex.Message; }
    }

    void Alert(string msg) => MessageBox.Show(this, msg, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
    void OpenChat()
    {
        try { Process.Start(new ProcessStartInfo(host.Url) { UseShellExecute = true }); }
        catch (Exception) { Alert("Ouvre " + host.Url + " dans un navigateur."); }
    }
    void ResetHost()
    {
        monitor.Stop();
        harness?.Dispose();
        harness = null;
        host?.Dispose();
        host = null;
        gpu.Enabled = models.Enabled = browse.Enabled = existing.Enabled = recommend.Enabled = true;
        stop.Enabled = claude.Enabled = false;
        hw = new Hardware();
        Describe();
    }

    void SaveCodingSetup(Install plan)
    {
        Harness.InstallShortcut(home, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Application.ExecutablePath);
        if (plan.Choice.IsQwen4) savedModels = plan.Models;
        File.WriteAllLines(CodingSettings, new[] { root, Backend, plan.Choice.Id, savedModels ?? "", plan.Choice.LocalFile ?? "" });
    }

    void PrepareUpdate(Install plan, CancellationToken token, Action<string,int> progress)
    {
        if (!plan.Choice.SupportsCode) throw new InvalidOperationException("Ce modèle nécessite un contexte plus grand pour Claude Code.");
        plan.VerifyExisting();
        plan.PrepareEngine();
        using (var local = new Harness(home, plan.Choice)) local.Prepare(token, progress);
        token.ThrowIfCancellationRequested();
    }

    void InstallCode()
    {
        Action<string,int> status = (s,n) => { if (n == 0) Console.WriteLine(s); };
        var plan = new Install(root, Backend, Choice, CancellationToken.None, status, savedModels);
        PrepareUpdate(plan, CancellationToken.None, status);
        SaveCodingSetup(plan);
    }

    async void Launch(object sender, EventArgs e)
    {
        bool coding = sender == claude;
        bool updating = sender == update;
        if (!coding && host != null) { OpenChat(); return; }
        string project = null;
        if (coding)
        {
            using (var dialog = new FolderBrowserDialog { Description = "Choose a project folder for Claude Code" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                project = dialog.SelectedPath;
            }
        }
        monitor.Stop();
        work = new CancellationTokenSource();
        var token = work.Token;
        gpu.Enabled = models.Enabled = browse.Enabled = existing.Enabled = update.Enabled = recommend.Enabled = go.Enabled = claude.Enabled = false;
        stop.Enabled = true;
        Action<string,int> progress = (msg, pct) => BeginInvoke(new Action(() => {
            if (token.IsCancellationRequested || work == null) return;
            message.Text = msg;
            bar.Value = pct;
        }));
        var plan = host?.Plan ?? new Install(root, Backend, Choice, token, progress, savedModels);
        try
        {
            Directory.CreateDirectory(home);
            if (updating)
            {
                await Task.Run(() => PrepareUpdate(plan, token, progress), token);
                token.ThrowIfCancellationRequested();
                SaveCodingSetup(plan);
                ResetHost();
                bar.Value = 100;
                message.Text = "Harnais mis à jour. Ouvre « Code with Local AI » sur le Bureau après avoir fermé cette fenêtre, ou clique sur « Coder avec Claude Code ».";
                return;
            }
            if (coding && harness == null)
            {
                harness = new Harness(home, plan.Choice);
                await Task.Run(() => harness.Prepare(token, progress), token);
            }
            if (host == null)
            {
                File.WriteAllLines(Settings, new[] { root, Backend, plan.Choice.Id });
                await Task.Run(() => plan.Prepare(), token);
                host = new Host(plan);
                message.Text = "Chargement de " + Choice.Title + "…";
                bar.Style = ProgressBarStyle.Marquee;
                await Task.Run(() => host.Start(token), token);
            }
            token.ThrowIfCancellationRequested();
            if (coding)
            {
                if (!harness.Running)
                {
                    message.Text = "Démarrage du harnais Claude Code Local…";
                    await Task.Run(() => harness.Start(host.Url, token), token);
                    token.ThrowIfCancellationRequested();
                    try { SaveCodingSetup(plan); }
                    catch (Exception ex) { Alert("Impossible de sauvegarder le raccourci.\n" + ex.Message); }
                }
                Process.Start(harness.Claude(project)).Dispose();
                message.Text = "Claude Code · " + Choice.Title + "\nHarnais local · " + harness.Url;
            }
            else
            {
                message.Text = "Modèle prêt · " + host.Url + "\nAPI locale · " + host.Url + "/v1";
                OpenChat();
            }
            hint.Text = "Garde cette fenêtre ouverte pendant la session. Arrêter libère la mémoire et permet de changer de modèle.";
            claude.Text = "Coder avec Claude Code";
            go.Enabled = true;
            claude.Enabled = Choice.SupportsCode;
            bar.Value = 100;
            monitor.Start();
        }
        catch (Exception ex)
        {
            ResetHost();
            if (token.IsCancellationRequested) message.Text = "Arrêt terminé. Les téléchargements partiels sont conservés.";
            else Alert(ex.Message);
        }
        finally
        {
            bar.Style = ProgressBarStyle.Blocks;
            work.Dispose();
            work = null;
            if (closing) Close();
        }
    }
}
