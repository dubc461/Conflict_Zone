using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Threading;

namespace ConflictZoneLaunchCN
{
    public partial class LauncherWindow
    {
        // Opt in only. Keep I/O, pixel reads and continuous rendering out of the input path.
        void EnableTabTimings()
        {
            var buffer = new StringBuilder("elapsed_ms,tab,event,input_age_ms\r\n");
            var clock = Stopwatch.StartNew();
            Action<string, string, int?> record = (tab, stage, stamp) =>
            {
                double elapsed = clock.Elapsed.TotalMilliseconds;
                if (buffer.Length >= 1024 * 1024) return;
                buffer.AppendFormat(CultureInfo.InvariantCulture, "{0:F2},{1},{2},{3}\r\n",
                    elapsed, tab, stage, stamp.HasValue ? unchecked(Environment.TickCount - stamp.Value).ToString(CultureInfo.InvariantCulture) : "");
            };

            foreach (var button in new[] { TabMissionBtn, TabDisplayBtn, TabPatchBtn })
            {
                string tab = button.Name;
                button.PreviewMouseLeftButtonDown += (s, e) => record(tab, "down", e.Timestamp);
                button.PreviewMouseLeftButtonUp += (s, e) => record(tab, "up", e.Timestamp);
                button.GotKeyboardFocus += (s, e) => record(tab, "focus", e.Timestamp);
                // The regular Checked handler has already switched the page.
                button.Checked += delegate {
                    if (!IsLoaded || initializing) return;
                    record(tab, "selected", null);
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => record(tab, "after_layout", null)));
                    Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => record(tab, "idle", null)));
                };
            }

            Closed += delegate {
                try
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConflictZone_CN");
                    Directory.CreateDirectory(dir);
                    string name = "tabs-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".csv";
                    File.WriteAllText(Path.Combine(dir, name), buffer.ToString(), new UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    // A diagnostics failure must not stop the launcher from closing.
                    Trace.WriteLine(ex.Message);
                }
            };
        }
    }
}
