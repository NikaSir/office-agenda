#nullable disable
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace OutlookAgenda
{
    // Preview uses a private MCI waveaudio device, not PlaySound's process-wide
    // notification channel. Closing the preview cannot cancel a real notification.
    internal sealed class OfficeSoundPreview : IDisposable
    {
        private readonly string alias = "otpreview" + Guid.NewGuid().ToString("N");
        private readonly Forms.Timer timer = new Forms.Timer { Interval = 100 };
        private bool opened;
        internal event Action Changed;
        internal bool Active { get { return opened; } }
        internal OfficeSoundPreview() { timer.Tick += delegate { Poll(); }; }
        internal static string Preset(string name)
        {
            if (name != "NewMail.wav" && name != "UrgentMail.wav" && name != "MeetingReminder.wav" && name != "MeetingNow.wav") return null;
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return string.IsNullOrEmpty(docs) ? null : Path.Combine(docs, "Office Tools", "Sound", name);
        }
        internal static string WindowsWave(string name)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"AppEvents\Schemes\Apps\.Default\" + name + @"\.Current"))
                {
                    var path = key == null ? null : key.GetValue(null) as string;
                    return string.IsNullOrEmpty(path) ? null : Environment.ExpandEnvironmentVariables(path);
                }
            }
            catch { return null; }
        }
        internal bool Play(string path)
        {
            Stop();
            if (string.IsNullOrEmpty(path) || path.IndexOf('"') >= 0 || path.IndexOf('\r') >= 0 || path.IndexOf('\n') >= 0 ||
                !Path.IsPathRooted(path) || !string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return false;
            if (Command("open \"" + path + "\" type waveaudio alias " + alias) != 0) return false;
            opened = true;
            if (Command("play " + alias + " from 0") != 0) { Stop(); return false; }
            timer.Start(); Changed?.Invoke(); return true;
        }
        private void Poll()
        {
            var result = new StringBuilder(32);
            if (Mci("status " + alias + " mode", result, result.Capacity, IntPtr.Zero) != 0 ||
                !String.Equals(result.ToString(), "playing", StringComparison.OrdinalIgnoreCase)) Stop();
        }
        internal void Stop()
        {
            timer.Stop();
            if (!opened) return;
            Command("stop " + alias); Command("close " + alias); opened = false; Changed?.Invoke();
        }
        private static uint Command(string value) { return Mci(value, null, 0, IntPtr.Zero); }
        [DllImport("winmm.dll", EntryPoint="mciSendStringW", CharSet=CharSet.Unicode, ExactSpelling=true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint Mci(string command, StringBuilder response, int length, IntPtr callback);
        public void Dispose() { Stop(); timer.Dispose(); }
    }
}
