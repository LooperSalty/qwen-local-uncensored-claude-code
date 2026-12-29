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
[assembly: AssemblyVersion("1.0.0.0")]

internal sealed class MainWindow : Form
{
    readonly ComboBox gpu = new ComboBox(), models = new ComboBox();
    readonly Label machine, details, message, folder;
    readonly Button go, browse, stop, claude, recommend;
    readonly ProgressBar bar = new ProgressBar();
    readonly Color accent = Color.FromArgb(0, 98, 91);
    readonly Color ink = Color.FromArgb(24, 39, 57);
    readonly string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QwenLocal");
    readonly System.Windows.Forms.Timer monitor = new System.Windows.Forms.Timer { Interval = 1800 };
    Hardware hw = new Hardware();
    CancellationTokenSource work;
    Host host;
    string root;
    bool closing;
    string Backend => new[] { "NVIDIA", "AMD", "CPU" }[gpu.SelectedIndex];
    Model Choice => (Model)models.SelectedItem;
    string Settings => Path.Combine(home, "selection.txt");

    [STAThread]
    static void Main()
    {
        using (var mutex = new Mutex(true, @"Local\QwenLocalLauncher", out bool first))
        {
            if (!first) { MessageBox.Show("Qwen Local est déjà ouvert."); return; }
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try { Application.Run(new MainWindow()); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Qwen Local"); }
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

    internal MainWindow()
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
        ClientSize = new Size(640, 536);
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
                AutoSelect();
            }
        });
        message = TextAt("", 328, 51);
        Place(bar, 28, 383, 584, 9);
        go = ActionAt("Installer et lancer", 28, 414, 286, Launch, true);
        claude = ActionAt("Claude Code…", 327, 418, 150, (s,e) => {
            using (var dialog = new FolderBrowserDialog { Description = "Projet à ouvrir dans Claude Code" })
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    try { host.Claude(dialog.SelectedPath); } catch (Exception ex) { Alert(ex.Message); }
        });
        stop = ActionAt("Arrêter", 490, 418, 122, (s,e) => {
            if (work != null) { work.Cancel(); stop.Enabled = false; message.Text = "Arrêt en cours…"; }
            else ResetHost();
        });
        TextAt("Le serveur reste sur ce PC. Ferme cette fenêtre pour libérer la mémoire.", 480, 47).ForeColor = Color.DimGray;
        stop.Enabled = claude.Enabled = false;
        root = home;
        string[] last = Array.Empty<string>();
        try { if (File.Exists(Settings)) last = File.ReadAllLines(Settings); } catch (IOException) { }
        if (last.Length == 3 && Directory.Exists(last[0])) root = last[0];
        string backend = last.Length == 3 ? last[1] : hw.Preferred;
        gpu.SelectedIndex = backend == "NVIDIA" ? 0 : backend == "AMD" ? 1 : 2;
        var previous = Catalog.Models.FirstOrDefault(m => last.Length == 3 && m.Id == last[2]);
        var q4 = Catalog.Models.Single(m => m.IsQwen4);
        if (previous != null) models.SelectedItem = previous;
        else if (q4.Files.All(a => File.Exists(Path.Combine(Plan(q4).Models, a.Name)))) models.SelectedItem = q4;
        else AutoSelect();
        gpu.SelectedIndexChanged += (s,e) => AutoSelect();
        models.SelectedIndexChanged += (s,e) => Describe();
        monitor.Tick += (s,e) => {
            if (host != null && !host.Running) { ResetHost(); message.Text = "Serveur arrêté. Consulte server.log dans le dossier d’installation."; }
        };
        FormClosing += (s,e) => {
            if (work != null) { closing = true; work.Cancel(); e.Cancel = true; }
            else { monitor.Stop(); host?.Dispose(); }
        };
        Describe();
    }

    Install Plan(Model m) => new Install(root, Backend, m, CancellationToken.None, null);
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
            go.Enabled = free >= plan.Required;
            long missing = plan.Missing();
            go.Text = missing > 0 ? "Installer et lancer" : "Vérifier et lancer";
            message.Text = !go.Enabled ? "Espace insuffisant. Il faut " + Catalog.GB(plan.Required) + " libres." :
                (missing > 0 ? "À télécharger avec le moteur · " + Catalog.GB(missing) : "Tous les fichiers sont présents.") +
                (plan.Models.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) ? "\nSource · Hugging Face et GitHub" : "\nPoids réutilisés depuis " + plan.Models);
        }
        catch (Exception ex) { go.Enabled = false; message.Text = ex.Message; }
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
        host?.Dispose();
        host = null;
        gpu.Enabled = models.Enabled = browse.Enabled = recommend.Enabled = true;
        stop.Enabled = claude.Enabled = false;
        hw = new Hardware();
        Describe();
    }

    async void Launch(object sender, EventArgs e)
    {
        if (host != null) { OpenChat(); return; }
        work = new CancellationTokenSource();
        var token = work.Token;
        gpu.Enabled = models.Enabled = browse.Enabled = recommend.Enabled = go.Enabled = false;
        stop.Enabled = true;
        var plan = new Install(root, Backend, Choice, token, (msg, pct) =>
            BeginInvoke(new Action(() => {
                if (token.IsCancellationRequested || work == null) return;
                message.Text = msg;
                bar.Value = pct;
            })));
        try
        {
            Directory.CreateDirectory(home);
            File.WriteAllLines(Settings, new[] { root, Backend, Choice.Id });
            await Task.Run(() => plan.Prepare(), token);
            host = new Host(plan);
            message.Text = "Chargement de " + Choice.Title + "…";
            bar.Style = ProgressBarStyle.Marquee;
            await Task.Run(() => host.Start(token), token);
            token.ThrowIfCancellationRequested();
            message.Text = "Modèle prêt · " + host.Url + "\nAPI locale · " + host.Url + "/v1";
            go.Text = "Ouvrir la discussion";
            go.Enabled = true;
            claude.Enabled = Choice.Context >= 8192;
            bar.Value = 100;
            monitor.Start();
            OpenChat();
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
