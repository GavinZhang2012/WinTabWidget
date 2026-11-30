using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace WinTabWidget
{
    // Runs pinned apps. A pin's command can be:
    //   C:\Apps\thing.exe                     a file (exe, shortcut, document, folder…)
    //   "C:\Program Files\x\x.exe" --flag     a quoted path ("Copy as path" adds the quotes) with arguments
    //   C:\Program Files\x\x.exe --flag       the same without quotes
    //   %USERPROFILE%\Documents               environment variables
    //   https://example.com, notepad, ms-settings:   websites, app names, Windows links
    //   shell:AppsFolder\<app id>             an app picked from the Apps list (works for Store apps too)
    internal static class Launcher
    {
        public const string AppsFolderPrefix = @"shell:AppsFolder\";

        // Turns the setting into something Windows can start.
        public static ProcessStartInfo Parse(string command)
        {
            string c = Environment.ExpandEnvironmentVariables((command ?? "").Trim());
            if (c.Length == 0) return null;

            if (c.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
                return new ProcessStartInfo("explorer.exe", "\"" + c + "\"") { UseShellExecute = true };

            string file = c, args = "";
            if (c.StartsWith("\""))
            {
                int end = c.IndexOf('"', 1);
                if (end > 0) { file = c.Substring(1, end - 1); args = c.Substring(end + 1).Trim(); }
                else file = c.Trim('"');
            }
            else if (!File.Exists(c) && !Directory.Exists(c))
            {
                // An unquoted path with spaces plus arguments: use the longest start that's a real file.
                int space = c.Length;
                while (space > 0 && (space = c.LastIndexOf(' ', space - 1)) > 0)
                {
                    string head = c.Substring(0, space);
                    if (File.Exists(head)) { file = head; args = c.Substring(space + 1).Trim(); break; }
                }
            }

            var psi = new ProcessStartInfo(file, args) { UseShellExecute = true };
            // Programs often expect to start in their own folder. (Shortcuts carry their own start folder.)
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (File.Exists(file) && (ext == ".exe" || ext == ".bat" || ext == ".cmd"))
                psi.WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(file));
            return psi;
        }

        // A problem worth telling the user about before saving, or null if it looks fine.
        public static string Check(string command)
        {
            string c = Environment.ExpandEnvironmentVariables((command ?? "").Trim());
            if (c.Length == 0) return "Pick an app first (Apps or Browse), or type a path or website.";
            if (c.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase)) return null;
            var psi = Parse(c);
            string file = psi.FileName;
            bool looksLikePath = file.Length > 2 && (file[1] == ':' || file.StartsWith(@"\\"));
            if (looksLikePath && !File.Exists(file) && !Directory.Exists(file)) return "Can't find " + file;
            return null;
        }

        // Starts it, then makes sure its window comes to the front. Windows usually won't let a
        // background app hand focus to a new window, so the new window would open behind everything.
        // Returns an error message, or null if it started.
        public static string Run(string command)
        {
            var psi = Parse(command);
            if (psi == null) return "That pinned app has nothing to open.";
            var before = new HashSet<IntPtr>(WindowList.AppWindowHandles());
            try { Process.Start(psi); }
            catch (Exception ex) { return ex.Message; }
            BringNewWindowForward(before);
            return null;
        }

        // ---- Icons for pinned apps ----

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int AssocQueryString(int flags, int str, string assoc, string extra, StringBuilder output, ref int size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int SearchPath(string path, string file, string ext, int size, StringBuilder output, IntPtr filePart);

        // The icon for whatever the command opens: the app's own icon, the file's icon, or your browser's
        // icon for a website. Null if there's nothing sensible to show.
        public static Bitmap IconFor(string command, int size)
        {
            try
            {
                string c = Environment.ExpandEnvironmentVariables((command ?? "").Trim());
                if (c.Length == 0) return null;
                if (c.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
                    return InstalledApps.Icon(new InstalledApp { Id = c.Substring(AppsFolderPrefix.Length) }, size);

                string file = Parse(c).FileName;
                Uri uri;
                if (Uri.TryCreate(file, UriKind.Absolute, out uri) && !uri.IsFile)
                {
                    // A website (or another link like mailto:): use the program Windows opens it with.
                    file = Associated(uri.Scheme);
                    if (file == null) return null;
                }
                else if (!File.Exists(file) && !Directory.Exists(file))
                {
                    // A name like "notepad": find it the way the Run box would.
                    var found = new StringBuilder(1024);
                    if (SearchPath(null, file, ".exe", found.Capacity, found, IntPtr.Zero) == 0) return null;
                    file = found.ToString();
                }
                return InstalledApps.ShellIcon(Path.GetFullPath(file), size);
            }
            catch (Exception) { return null; }
        }

        private static string Associated(string scheme)
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            // 2 = ASSOCSTR_EXECUTABLE
            return AssocQueryString(0, 2, scheme, "open", sb, ref size) == 0 && File.Exists(sb.ToString()) ? sb.ToString() : null;
        }

        // Watches for up to 8 seconds for a window that wasn't there before, then brings it forward.
        private static void BringNewWindowForward(HashSet<IntPtr> before)
        {
            var timer = new Timer { Interval = 100 };
            var started = DateTime.UtcNow;
            timer.Tick += delegate
            {
                IntPtr found = IntPtr.Zero;
                foreach (var h in WindowList.AppWindowHandles())
                    if (!before.Contains(h)) { found = h; break; }
                bool timeUp = (DateTime.UtcNow - started).TotalSeconds > 8;
                if (found == IntPtr.Zero && !timeUp) return;
                timer.Stop();
                timer.Dispose();
                if (found != IntPtr.Zero && NativeMethods.GetForegroundWindow() != found)
                    NativeMethods.ForceForeground(found);
            };
            timer.Start();
        }
    }
}
