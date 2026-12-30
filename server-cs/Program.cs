using System.Diagnostics;

namespace PcHwMonitor;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var once = new Mutex(true, "PcHwMonitorServer", out var first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        var server = new Server();
        server.Start();

        var window = new Form { Text = "PC HW Monitor", Width = 460, Height = 380, StartPosition = FormStartPosition.CenterScreen };
        var list = new ListBox { Dock = DockStyle.Fill };
        var startup = new CheckBox { Text = "Start with Windows", Dock = DockStyle.Bottom, Checked = Task("/query") };
        var remove = new Button { Text = "Forget all paired phones", Dock = DockStyle.Bottom, Height = 36 };
        var code = new TextBox { Text = "Certificate code: " + server.Pin, ReadOnly = true, Dock = DockStyle.Top };
        window.Controls.AddRange(new Control[] { list, code, startup, remove });
        startup.Click += (_, _) => startup.Checked = startup.Checked
            ? Task("/create", "/f", "/sc", "onlogon", "/rl", "highest", "/tr", $"\"{Environment.ProcessPath}\"")
            : !Task("/delete", "/f");
        remove.Click += (_, _) => server.ForgetPhones();
        window.FormClosing += (_, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; window.Hide(); }
        };
        var refresh = new System.Windows.Forms.Timer { Interval = 1000 };
        refresh.Tick += (_, _) =>
        {
            list.DataSource = server.Phones.Values.DefaultIfEmpty("No phone is connected").ToList();
        };
        refresh.Start();

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open PC HW Monitor", null, (_, _) => { window.Show(); window.Activate(); });
        menu.Items.Add("Exit", null, (_, _) => Application.Exit());
        using var tray = new NotifyIcon { Icon = SystemIcons.Application, Text = "PC HW Monitor", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (_, _) => { window.Show(); window.Activate(); };
        Application.Run();
    }

    // A logon task with highest rights starts the sensors without a UAC prompt.
    static bool Task(string verb, params string[] rest)
    {
        var info = new ProcessStartInfo("schtasks") { CreateNoWindow = true, UseShellExecute = false };
        foreach (var a in new[] { verb, "/tn", "PcHwMonitor" }.Concat(rest)) info.ArgumentList.Add(a);
        using var p = Process.Start(info);
        p.WaitForExit();
        return p.ExitCode == 0;
    }
}
