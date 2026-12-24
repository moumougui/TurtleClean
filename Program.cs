using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace GeekPlus
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Optional CLI self-test mode: --selftest prints discovered summary to stdout
            if (args != null && args.Length > 0 && args[0].Equals("--selftest", StringComparison.OrdinalIgnoreCase))
            {
                RunSelfTest();
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                MessageBox.Show("发生界面异常：\n" + e.Exception.Message, "TurtleClean 错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            try
            {
                Application.Run(new MainForm());
            }
            catch (Exception ex)
            {
                MessageBox.Show("启动失败：\n" + ex.ToString(), "TurtleClean 启动错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void RunSelfTest()
        {
            var engine = new AppDiscoveryEngine();
            var opts = new DiscoveryOptions { IncludeStoreApps = false, IncludeSystemComponents = false };
            List<InstalledApp> apps = engine.DiscoverAll(opts, null);
            Console.WriteLine("Discovered apps: " + apps.Count);

            var bySource = apps.GroupBy(a => a.GetSourceCategoryName());
            foreach (var g in bySource)
                Console.WriteLine("  - " + g.Key + ": " + g.Count());

            // Calculate size for top 10 apps with valid paths + any Riot/Valorant/Steam/WeGame app
            var sample = apps.Where(a => a.SourceType != AppSourceType.RegistryDesktop || a.DisplayName.IndexOf("VALORANT", StringComparison.OrdinalIgnoreCase) >= 0 || a.DisplayName.Contains("无畏契约"))
                             .Take(10)
                             .ToList();
            if (sample.Count == 0) sample = apps.Where(a => a.RelatedPaths.Count > 0).Take(5).ToList();

            foreach (InstalledApp app in sample)
            {
                DiskSizeCalculator.CalculateAppSize(app, CancellationToken.None);
                Console.WriteLine(string.Format("[{0}] {1} | Actual={2} | Reg={3} | Paths={4}",
                    app.GetSourceCategoryName(),
                    app.DisplayName,
                    FormatHelper.FormatBytes(app.ActualDiskBytes),
                    app.RegistryEstimatedBytes > 0 ? FormatHelper.FormatBytes(app.RegistryEstimatedBytes) : "-",
                    app.RelatedPaths.Count));
                foreach (PathSizeEntry rp in app.RelatedPaths)
                    Console.WriteLine(string.Format("     * {0}: {1} ({2})", rp.Label, FormatHelper.FormatBytes(rp.SizeBytes), rp.Path));
            }
        }
    }
}
