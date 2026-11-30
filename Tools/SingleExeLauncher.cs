// One-file launcher for ThirdPartyTool, built by Tools\Build-SingleExe.ps1 (not part of ThirdPartyTool.csproj).
// The whole Release folder is embedded as payload.zip. The first start unpacks it to
// %LOCALAPPDATA%\BLogic\ThirdPartyTool\<version>_<build id>\ and every start runs ThirdPartyTool.exe from there,
// so the tool keeps its .exe.config, log4net, Logs folder and self-update exactly as in the normal install.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("ThirdPartyTool")]
[assembly: AssemblyProduct("ThirdPartyTool")]
[assembly: AssemblyDescription("ThirdPartyTool (single file)")]
[assembly: AssemblyVersion("__VERSION__")]
[assembly: AssemblyFileVersion("__VERSION__")]

static class SingleExeLauncher
{
    const string PayloadName = "payload.zip";
    const string DoneMarker = ".extracted";
    const string ExtractOnlyArg = "--extract-only";

    [STAThread]
    static int Main(string[] args)
    {
        bool extractOnly = args.Any(a => string.Equals(a, ExtractOnlyArg, StringComparison.OrdinalIgnoreCase));
        try
        {
            Assembly self = Assembly.GetExecutingAssembly();
            string version = self.GetName().Version.ToString();
            string buildId = self.ManifestModule.ModuleVersionId.ToString("N").Substring(0, 12);
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BLogic", "ThirdPartyTool");
            string dir = Path.Combine(root, version + "_" + buildId);
            string exe = Path.Combine(dir, "ThirdPartyTool.exe");

            if (!File.Exists(Path.Combine(dir, DoneMarker)))
                Extract(self, dir, version);

            if (extractOnly)
            {
                Console.WriteLine(dir);
                return 0;
            }

            string arguments = string.Join(" ", args.Select(Quote));
            Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = true, WorkingDirectory = dir });
            return 0;
        }
        catch (Win32Exception ex)
        {
            if (ex.NativeErrorCode == 1223) return 1; // the user said No to the UAC prompt
            return Fail(ex, extractOnly);
        }
        catch (Exception ex)
        {
            return Fail(ex, extractOnly);
        }
    }

    /// <summary>Unpacks into a temporary folder first and renames it at the end, so a cut-off start never leaves half a tool.</summary>
    static void Extract(Assembly self, string dir, string version)
    {
        string tmp = dir + ".tmp" + Process.GetCurrentProcess().Id;
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Directory.CreateDirectory(tmp);
        string tmpFull = Path.GetFullPath(tmp).TrimEnd('\\') + "\\";

        using (Stream stream = self.GetManifestResourceStream(PayloadName))
        {
            if (stream == null) throw new InvalidOperationException("The tool files are missing from this exe.");
            using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    string target = Path.GetFullPath(Path.Combine(tmp, entry.FullName));
                    if (!target.StartsWith(tmpFull, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Bad file name in the package: " + entry.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                }
            }
        }
        File.WriteAllText(Path.Combine(tmp, DoneMarker), version);

        // A folder without the marker is an earlier start that was cut off: replace it.
        if (Directory.Exists(dir) && !File.Exists(Path.Combine(dir, DoneMarker)))
            Directory.Delete(dir, true);
        try
        {
            Directory.Move(tmp, dir);
        }
        catch (IOException)
        {
            // Another start of the same exe finished first: use its copy.
            if (!File.Exists(Path.Combine(dir, DoneMarker))) throw;
            Directory.Delete(tmp, true);
        }
    }

    static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return arg;
        return "\"" + arg.Replace("\"", "\\\"") + "\"";
    }

    static int Fail(Exception ex, bool console)
    {
        string message = "ThirdPartyTool could not start:" + Environment.NewLine + ex.Message;
        if (console) Console.Error.WriteLine(message);
        else MessageBox.Show(message, "ThirdPartyTool", MessageBoxButtons.OK, MessageBoxIcon.Error);
        return 1;
    }
}
