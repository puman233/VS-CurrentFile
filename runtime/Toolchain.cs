using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace VSCurrentFile
{
    public sealed class HealthCheck
    {
        public string code { get; set; }
        public bool success { get; set; }
        public string message { get; set; }
    }

    public sealed class HealthReport
    {
        public bool success { get; set; }
        public string version { get; set; } = Store.Version;
        public string compilerVersion { get; set; }
        public List<HealthCheck> checks { get; set; } = new List<HealthCheck>();
    }

    public static class ToolchainHealth
    {
        // Read-only preflight: no compiler inputs, build cache, installer, or user configuration writes.
        public static HealthReport Check(string vsRoot) => Toolchain.Probe(vsRoot).Report;
    }

    internal sealed class ToolchainState
    {
        internal HealthReport Report = new HealthReport();
        internal Dictionary<string, string> Environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal string Compiler;
        internal string Linker;
    }

    internal static class Toolchain
    {
        private const string Repair = "Open Visual Studio Installer, modify Visual Studio 2026, and install Desktop development with C++, including MSVC x64/x86 tools and a Windows SDK.";

        internal static int Run(string executable, string arguments, string cwd, IDictionary<string, string> environment, Action<string> log,
            Encoding encoding = null, bool unicodeOutput = false)
        {
            var start = new ProcessStartInfo(executable, arguments) { WorkingDirectory = cwd, UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = encoding ?? Encoding.Default, StandardErrorEncoding = encoding ?? Encoding.Default };
            if (environment != null) foreach (var pair in environment) start.EnvironmentVariables[pair.Key] = pair.Value;
            // A VS host may have supplied handles that are invalid in this helper. Never reuse its output channels.
            start.EnvironmentVariables.Remove("VS_UNICODE_OUTPUT");
            start.EnvironmentVariables.Remove("SARIF_OUTPUT_PIPE");
            using (var unicodePipe = unicodeOutput ? new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable) : null)
            using (var process = new Process { StartInfo = start })
            {
                // MSVC uses the same inherited UTF-16 pipe contract as the VS C++ build tasks. Redirected ANSI
                // stdout alone irreversibly replaces filenames outside the system code page with question marks.
                if (unicodePipe != null) start.EnvironmentVariables["VS_UNICODE_OUTPUT"] = unicodePipe.GetClientHandleAsString();
                object gate = new object();
                Action<string> receive = line => { if (line != null) lock (gate) log?.Invoke(line); };
                process.OutputDataReceived += (s, e) => receive(e.Data);
                process.ErrorDataReceived += (s, e) => receive(e.Data);
                process.Start();
                Task unicodePump = null;
                if (unicodePipe != null)
                {
                    // Only the child owns the writer after Start. Closing our copy permits EOF, including tool failures.
                    unicodePipe.DisposeLocalCopyOfClientHandle();
                    unicodePump = Task.Run(() => {
                        using (var reader = new StreamReader(unicodePipe, Encoding.Unicode, false, 4096, true))
                        {
                            string line;
                            while ((line = reader.ReadLine()) != null) receive(line);
                        }
                    });
                }
                process.BeginOutputReadLine(); process.BeginErrorReadLine();
                process.WaitForExit(); // Also drains both asynchronous stdout/stderr readers.
                unicodePump?.GetAwaiter().GetResult();
                return process.ExitCode;
            }
        }

        private static bool Add(ToolchainState state, string code, bool success, string message)
        {
            state.Report.checks.Add(new HealthCheck { code = code, success = success, message = message });
            return success;
        }

        private static bool Under(string path, string parent) => Path.GetFullPath(path).StartsWith(
            Path.GetFullPath(parent).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

        private static bool FindFile(ToolchainState state, string variable, string file) => state.Environment.ContainsKey(variable) &&
            state.Environment[variable].Split(';').Where(p => !string.IsNullOrWhiteSpace(p)).Any(p => File.Exists(Path.Combine(p.Trim().Trim('"'), file)));

        private static string Installation(string root)
        {
            string locator = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
            if (!File.Exists(locator)) throw new InvalidOperationException("VS Installer/vswhere is missing; repair Visual Studio Installer before checking the C++ toolchain.");
            var output = new StringBuilder();
            int code = Run(locator, "-all -products * -version [18.0,19.0) -format json -utf8", System.Environment.SystemDirectory, null, line => output.AppendLine(line), Store.Utf8);
            if (code != 0) throw new InvalidOperationException("VS Installer could not enumerate trusted Visual Studio 2026 installations.");
            var instances = new JavaScriptSerializer().Deserialize<List<Dictionary<string, object>>>(output.ToString());
            foreach (var instance in instances ?? new List<Dictionary<string, object>>())
            {
                object path, resolved, version;
                instance.TryGetValue("installationPath", out path); instance.TryGetValue("resolvedInstallationPath", out resolved); instance.TryGetValue("installationVersion", out version);
                foreach (string registered in new[] { path as string, resolved as string })
                    if (!string.IsNullOrWhiteSpace(registered) && string.Equals(Path.GetFullPath(registered).TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase))
                        return Convert.ToString(version);
            }
            throw new InvalidOperationException("The selected directory is not a registered Visual Studio 2026 installation. Select its installation root from VS Installer.");
        }

        internal static ToolchainState Probe(string vsRoot)
        {
            var state = new ToolchainState(); string stage = "vs.installation";
            try
            {
                if (string.IsNullOrWhiteSpace(vsRoot)) throw new InvalidOperationException("A Visual Studio 2026 installation root is required.");
                string root = Path.GetFullPath(vsRoot).TrimEnd('\\');
                if (!Directory.Exists(root)) throw new InvalidOperationException("The Visual Studio installation directory does not exist. " + Repair);
                string version = Installation(root);
                // cmd expands these characters even inside quotes. Never pass an unverified or expandable path to it.
                if (root.IndexOfAny(new[] { '%', '!', '"', '\r', '\n' }) >= 0) throw new InvalidOperationException("The registered VS installation path cannot be safely imported. Use an installation path without percent, exclamation, or quote characters.");
                Add(state, stage, true, "Registered Visual Studio " + version + ".");
                stage = "vs.devcmd";
                string dev = Path.Combine(root, "Common7", "Tools", "VsDevCmd.bat");
                if (!Add(state, stage, File.Exists(dev), File.Exists(dev) ? "VS developer environment script is present." : "VsDevCmd.bat is missing. " + Repair)) return state;
                stage = "environment.x64";
                var errors = new List<string>();
                string command = "/d /s /c \"call " + Store.Quote(dev) + " -no_logo -arch=x64 -host_arch=x64 >nul && set\"";
                int code = Run(Path.Combine(System.Environment.SystemDirectory, "cmd.exe"), command, System.Environment.SystemDirectory,
                    new Dictionary<string, string> { { "VSLANG", "1033" }, { "VSCMD_SKIP_SENDTELEMETRY", "1" } }, line => {
                        int separator = line.IndexOf('=');
                        if (separator > 0) state.Environment[line.Substring(0, separator)] = line.Substring(separator + 1);
                        else if (!string.IsNullOrWhiteSpace(line)) errors.Add(line);
                    });
                bool imported = code == 0 && state.Environment.ContainsKey("VCToolsInstallDir");
                if (!Add(state, stage, imported, imported ? "x64 compiler environment loaded." : "Could not load the x64 developer environment. " + Repair + (errors.Count == 0 ? "" : " " + string.Join(" ", errors)))) return state;
                state.Environment["VSLANG"] = "1033";
                // Keep external CL/LINK option injection from changing a captured build request.
                foreach (string variable in new[] { "CL", "_CL_", "LINK", "_LINK_" }) state.Environment[variable] = "";
                string bin = Path.Combine(state.Environment["VCToolsInstallDir"], "bin", "Hostx64", "x64");
                if (!Under(bin, root)) throw new InvalidOperationException("The developer script selected tools outside the registered VS installation. Repair its C++ workload.");
                state.Compiler = Path.Combine(bin, "cl.exe"); state.Linker = Path.Combine(bin, "link.exe");
                stage = "msvc.compiler";
                bool compiler = File.Exists(state.Compiler);
                Add(state, stage, compiler, compiler ? "MSVC Hostx64/x64 cl.exe is present." : "The MSVC x64 compiler cl.exe is missing. " + Repair);
                if (compiler) state.Report.compilerVersion = FileVersionInfo.GetVersionInfo(state.Compiler).ProductVersion;
                stage = "msvc.linker";
                Add(state, stage, File.Exists(state.Linker), File.Exists(state.Linker) ? "MSVC x64 link.exe is present." : "The MSVC x64 linker link.exe is missing. " + Repair);
                foreach (var check in new[] {
                    new[] { "msvc.headers", "INCLUDE", "vcruntime.h", "MSVC runtime headers" },
                    new[] { "msvc.cxx", "INCLUDE", "vector", "MSVC C++ standard library headers" },
                    new[] { "sdk.stdio", "INCLUDE", "stdio.h", "Windows SDK UCRT headers (stdio.h)" },
                    new[] { "sdk.windows", "INCLUDE", "windows.h", "Windows SDK headers (windows.h)" },
                    new[] { "sdk.kernel32", "LIB", "kernel32.lib", "Windows SDK x64 libraries (kernel32.lib)" },
                    new[] { "sdk.ucrt", "LIB", "ucrt.lib", "Windows SDK UCRT libraries (ucrt.lib)" },
                    new[] { "msvc.runtime", "LIB", "msvcrtd.lib", "MSVC Debug CRT libraries" } })
                {
                    stage = check[0]; bool ready = FindFile(state, check[1], check[2]);
                    Add(state, stage, ready, ready ? check[3] + " are available." : check[3] + " are missing from the selected x64 environment. " + Repair);
                }
                state.Report.success = state.Report.checks.All(c => c.success);
            }
            catch (Exception ex)
            {
                Add(state, stage, false, ex.Message);
            }
            return state;
        }
    }
}
