using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RevitMCPCommandSet.Utils
{
    /// <summary>
    /// Closes the message box that Revit shows when the stored current print setting does not fit the
    /// printer ("&lt;printer&gt; cannot be used with the print setting &lt;name&gt;"). The box is modal and
    /// blocks the Revit thread that runs the command, so it is closed from a helper thread. Only
    /// message boxes of this process whose text names one of the given print settings are closed.
    /// </summary>
    public sealed class RevitWarningDismisser : IDisposable
    {
        private const uint WmClose = 0x0010;
        private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr lParam);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int count);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int count);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        private readonly string[] _settingNames;
        private readonly uint _processId = (uint)Process.GetCurrentProcess().Id;
        private volatile bool _stop;
        private int _closed;
        private readonly Thread _thread;

        public RevitWarningDismisser(IEnumerable<string> settingNames)
        {
            _settingNames = settingNames.Where(n => !string.IsNullOrEmpty(n)).ToArray();
            _thread = new Thread(Loop) { IsBackground = true, Name = "MCP warning dismisser" };
            _thread.Start();
        }

        public int ClosedCount => _closed;

        private void Loop()
        {
            while (!_stop)
            {
                try { EnumWindows(Visit, IntPtr.Zero); } catch { }
                Thread.Sleep(150);
            }
        }

        private bool Visit(IntPtr hwnd, IntPtr lParam)
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != _processId || !IsWindowVisible(hwnd)) return true;
            var cls = new StringBuilder(64);
            GetClassName(hwnd, cls, cls.Capacity);
            if (cls.ToString() != "#32770") return true;

            var texts = new StringBuilder();
            EnumChildWindows(hwnd, (child, _) =>
            {
                var text = new StringBuilder(512);
                GetWindowText(child, text, text.Capacity);
                texts.Append(text).Append(' ');
                return true;
            }, IntPtr.Zero);

            string content = texts.ToString();
            if (_settingNames.Any(name => content.Contains(name)))
            {
                PostMessage(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                Interlocked.Increment(ref _closed);
            }
            return true;
        }

        public void Dispose()
        {
            _stop = true;
            _thread.Join(1000);
        }
    }
}
