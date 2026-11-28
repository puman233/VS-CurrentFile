using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using EnvDTE;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace CLearn
{
    [Guid(PackageId)]
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    public sealed class CurrentFilePackage : AsyncPackage, IOleCommandTarget
    {
        public const string PackageId = "a36efc52-bacd-4bd5-adc2-68a95dd5e0aa";
        private DTE dte;
        private IVsRegisterPriorityCommandTarget router;
        private IVsOutputWindowPane output;
        private uint cookie;
        private bool busy, disposed;
        private WindowEvents windowEvents;
        private readonly HashSet<string> shortcutsConfigured = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();

        protected override async Task InitializeAsync(CancellationToken token, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(token);
            dte = (DTE)await GetServiceAsync(typeof(DTE));
            var window = (IVsOutputWindow)await GetServiceAsync(typeof(SVsOutputWindow));
            Guid pane = new Guid("8b56b47f-957d-4642-881c-323df7bcb270");
            window.CreatePane(ref pane, "C_Learn - Current File", 1, 0);
            window.GetPane(ref pane, out output);
            router = (IVsRegisterPriorityCommandTarget)await GetServiceAsync(typeof(SVsRegisterPriorityCommandTarget));
            ErrorHandler.ThrowOnFailure(router.RegisterPriorityCommandTarget(0, this, out cookie));
            windowEvents = dte.Events.WindowEvents;
            windowEvents.WindowActivated += OnWindowActivated;
            ConfigureShortcuts();
            Write("C_Learn current-file debugger loaded. Open a .c/.cpp file and press F5.\n");
        }

        private void OnWindowActivated(Window gotFocus, Window lostFocus) => ConfigureShortcuts();

        private static string[] Bindings(Command command)
        {
            object value = command.Bindings;
            if (value is Array array) return array.Cast<object>().Select(x => x.ToString()).ToArray();
            return value is string text ? new[] { text } : new string[0];
        }

        private static void SetBindings(Command command, string[] bindings)
        {
            if (Bindings(command).SequenceEqual(bindings)) return;
            command.Bindings = bindings.Cast<object>().ToArray();
        }

        private void ConfigureShortcuts()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string root = CurrentRoot();
            if (root == null || shortcutsConfigured.Contains(root)) return;
            try
            {
                var settings = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(root, "clearn.current-file.json"), Encoding.UTF8));
                string mode = settings.ContainsKey("shortcuts") ? (string)settings["shortcuts"] : "preserve";
                string backup = Path.Combine(root, "out", "current-file", "keybindings-before.json");
                if (mode == "restore")
                {
                    var previous = json.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(backup, Encoding.UTF8));
                    foreach (var pair in previous) SetBindings(dte.Commands.Item(pair.Key, 0), pair.Value);
                    shortcutsConfigured.Add(root);
                    Write("Previous keyboard bindings restored. Restart VS after changing shortcut mode.\n");
                    return;
                }
                if (mode != "standard") { shortcutsConfigured.Add(root); return; }
                string configured = Path.Combine(root, "out", "current-file", "keybindings-configured.json");
                if (File.Exists(configured)) { shortcutsConfigured.Add(root); return; }
                var changes = new Dictionary<string, string[]>();
                foreach (Command command in dte.Commands)
                {
                    try
                    {
                        var bindings = Bindings(command);
                        if (command.Name == "Debug.Start" || command.Name == "Debug.StartWithoutDebugging" || bindings.Any(IsLaunchKey))
                            changes[command.Name] = bindings;
                    }
                    catch { /* Some dynamic commands have no editable bindings. */ }
                }
                Directory.CreateDirectory(Path.GetDirectoryName(backup));
                if (!File.Exists(backup)) File.WriteAllText(backup, json.Serialize(changes), new UTF8Encoding(false));
                var original = json.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(backup, Encoding.UTF8));
                // Recover any partially applied first-time setup before applying a transactional change.
                foreach (var pair in original) SetBindings(dte.Commands.Item(pair.Key, 0), pair.Value);
                string scope = dte.LocaleID == 2052 ? "全局" : "Global";
                string globalBinding = original.Values.SelectMany(x => x).FirstOrDefault(IsLaunchKey);
                if (globalBinding != null) scope = globalBinding.Substring(0, globalBinding.LastIndexOf("::", StringComparison.Ordinal));
                var start = dte.Commands.Item("Debug.Start", 0);
                var run = dte.Commands.Item("Debug.StartWithoutDebugging", 0);
                try
                {
                    // Change complete launch bindings directly; do not transiently assign an empty
                    // binding collection (some localized VS command providers reject that value).
                    SetBindings(run, Bindings(run).Where(x => !IsLaunchKey(x)).Concat(new[] { scope + "::Ctrl+F5" }).ToArray());
                    SetBindings(start, Bindings(start).Where(x => !IsLaunchKey(x)).Concat(new[] { scope + "::F5" }).ToArray());
                }
                catch
                {
                    foreach (var pair in original) SetBindings(dte.Commands.Item(pair.Key, 0), pair.Value);
                    throw;
                }
                File.WriteAllText(configured, json.Serialize(new { scope, debug = Bindings(start), run = Bindings(run) }), new UTF8Encoding(false));
                shortcutsConfigured.Add(root);
                Write("Standard launch shortcuts enabled (F5 Debug / Ctrl+F5 Run); previous bindings backed up.\n");
            }
            catch (Exception ex) { Write("Keyboard setup: " + ex.Message + "\n"); }
        }

        private static bool IsLaunchKey(string binding)
        {
            int separator = binding.LastIndexOf("::", StringComparison.Ordinal);
            if (separator < 0) return false;
            string scope = binding.Substring(0, separator);
            if (scope != "Global" && scope != "全局") return false;
            string key = binding.Substring(separator + 2).Replace(" ", "");
            return key.Equals("F5", StringComparison.OrdinalIgnoreCase) || key.Equals("Ctrl+F5", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsStart(uint id) => id == (uint)VSConstants.VSStd97CmdID.Start || id == (uint)VSConstants.VSStd97CmdID.StartNoDebug;

        // Only walk parent directories for the two launch commands, never for ordinary editor commands.
        private string WorkspaceFor(string file)
        {
            if (string.IsNullOrWhiteSpace(file)) return null;
            var dir = new FileInfo(Path.GetFullPath(file)).Directory;
            while (dir != null)
            {
                string marker = Path.Combine(dir.FullName, "clearn.current-file.json");
                if (File.Exists(marker) && File.Exists(Path.Combine(dir.FullName, "CMakeLists.txt"))) return dir.FullName;
                dir = dir.Parent;
            }
            return null;
        }

        private string CurrentRoot()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var file = dte.ActiveDocument?.FullName;
                string root = WorkspaceFor(file);
                // No stale-document fallback: a document outside the workspace must pass through.
                return root;
            }
            catch { return null; }
        }

        private bool Handles(ref Guid group, uint id)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return !disposed && group == VSConstants.GUID_VSStandardCommandSet97 && IsStart(id)
                && dte.Debugger.CurrentMode == dbgDebugMode.dbgDesignMode && CurrentRoot() != null;
        }

        public int QueryStatus(ref Guid group, uint count, OLECMD[] commands, IntPtr text)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            // Never claim unknown command groups or alter other projects.
            if (group != VSConstants.GUID_VSStandardCommandSet97 || count == 0 || !IsStart(commands[0].cmdID))
                return (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
            if (!Handles(ref group, commands[0].cmdID)) return (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
            for (int i = 0; i < count; i++)
                if (IsStart(commands[i].cmdID)) commands[i].cmdf = (uint)(OLECMDF.OLECMDF_SUPPORTED | OLECMDF.OLECMDF_ENABLED);
            return VSConstants.S_OK;
        }

        public int Exec(ref Guid group, uint id, uint options, IntPtr input, IntPtr result)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!Handles(ref group, id)) return (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
            if (busy) { Write("Build already in progress; repeated launch ignored.\n"); return VSConstants.S_OK; }
            // Capture on the UI thread, before the first await. Later tab changes cannot retarget the build.
            Document document = dte.ActiveDocument;
            string source = document.FullName;
            string root = CurrentRoot();
            bool debug = id == (uint)VSConstants.VSStd97CmdID.Start;
            busy = true;
            JoinableTaskFactory.RunAsync(() => BuildAndLaunchAsync(root, source, document, debug));
            return VSConstants.S_OK;
        }

        private void Write(string text) => output?.OutputStringThreadSafe(text);
        private void Audit(string root, object value)
        {
            try
            {
                string dir = Path.Combine(root, "out", "current-file");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "launch-events.jsonl"), json.Serialize(value) + "\n", new UTF8Encoding(false));
            }
            catch { /* Audit failure must never hide the build result or launch a fallback program. */ }
        }

        private async Task BuildAndLaunchAsync(string root, string source, Document document, bool debug)
        {
            try
            {
                await JoinableTaskFactory.SwitchToMainThreadAsync();
                output.Activate();
                string extension = Path.GetExtension(source);
                if (!extension.Equals(".c", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".cpp", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Open a saved .c or .cpp exercise before launching. No previous executable was started.");
                if (!document.Saved)
                {
                    if (document.Save() == vsSaveStatus.vsSaveCancelled) throw new OperationCanceledException("Save cancelled; no executable was started.");
                    if (!document.Saved) throw new OperationCanceledException("The active document was not saved; no executable was started.");
                }
                var settings = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(root, "clearn.current-file.json"), Encoding.UTF8));
                if (settings.ContainsKey("enabled") && !(bool)settings["enabled"]) throw new InvalidOperationException("Current-file launching is disabled for this workspace.");
                string preset = settings.ContainsKey("preset") ? (string)settings["preset"] : "x64-debug";
                if (preset != "x64-debug" && preset != "x64-release") throw new InvalidOperationException("Unknown C_Learn preset.");
                string vsRoot = Directory.GetParent(Directory.GetParent(dte.FullName).FullName).Parent.FullName;
                string resultPath = Path.Combine(root, "out", "current-file", "request-" + Guid.NewGuid().ToString("N") + ".json");
                Directory.CreateDirectory(Path.GetDirectoryName(resultPath));
                string script = Path.Combine(root, "tools", "Build-CurrentExercise.ps1");
                string[] args = { "-NoLogo", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-WorkspaceRoot", root,
                    "-SourcePath", source, "-Preset", preset, "-VisualStudioRoot", vsRoot, "-ResultPath", resultPath };
                Write("\n[Current file] " + source + "\n[Mode] " + (debug ? "Debug" : "Run") + " / " + preset + "\n");
                Audit(root, new { phase = "build", source, debug, preset, utc = DateTime.UtcNow });
                int exit = await Task.Run(() => RunBuild(args, root));
                await JoinableTaskFactory.SwitchToMainThreadAsync();
                if (disposed) return;
                if (exit != 0 || !File.Exists(resultPath)) throw new InvalidOperationException("Build failed. No previous executable was started. See the C_Learn output above.");
                var built = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(resultPath, Encoding.UTF8));
                string exe = (string)built["executable"];
                string cwd = (string)built["workingDirectory"];
                if (!(bool)built["success"] || !File.Exists(exe) || !string.Equals((string)built["source"], source, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Build result does not match the captured document; launch cancelled.");
                if (dte.Debugger.CurrentMode != dbgDebugMode.dbgDesignMode)
                    throw new InvalidOperationException("Another debugging session started while building; launch cancelled.");
                // Launch the exact executable, bypassing CMake's Current Document .cpp-only lookup.
                var debugger = (IVsDebugger4)await GetServiceAsync(typeof(SVsShellDebugger));
                var targets = new[] { new VsDebugTargetInfo4 {
                    dlo = (uint)DEBUG_LAUNCH_OPERATION.DLO_CreateProcess,
                    bstrExe = exe, bstrCurDir = cwd, bstrArg = "",
                    guidLaunchDebugEngine = VSConstants.DebugEnginesGuids.NativeOnly_guid,
                    // Let VS host the console and preserve output after the exercise exits.
                    LaunchFlags = (uint)__VSDBGLAUNCHFLAGS158.DBGLAUNCH_IntegratedConsole |
                        (debug ? 0u : (uint)__VSDBGLAUNCHFLAGS.DBGLAUNCH_NoDebug),
                    fSendToOutputWindow = false
                }};
                debugger.LaunchDebugTargets4(1, targets, new VsDebugTargetProcessInfo[1]);
                Audit(root, new { phase = "launched", source, debug, executable = exe, workingDirectory = cwd, utc = DateTime.UtcNow });
                Write("[Launched] " + exe + "\n[Working directory] " + cwd + "\n");
            }
            catch (Exception ex)
            {
                await JoinableTaskFactory.SwitchToMainThreadAsync();
                Write("[C_Learn] " + ex.Message + "\n");
                Audit(root, new { phase = "blocked", source, debug, message = ex.Message, utc = DateTime.UtcNow });
            }
            finally
            {
                await JoinableTaskFactory.SwitchToMainThreadAsync();
                busy = false;
            }
        }

        private int RunBuild(string[] args, string root)
        {
            var start = new ProcessStartInfo {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = string.Join(" ", args.Select(QuoteArgument)), WorkingDirectory = root,
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            using (var process = new System.Diagnostics.Process { StartInfo = start })
            {
                process.OutputDataReceived += (s, e) => { if (e.Data != null) Write(e.Data + "\n"); };
                process.ErrorDataReceived += (s, e) => { if (e.Data != null) Write(e.Data + "\n"); };
                process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine(); process.WaitForExit();
                return process.ExitCode;
            }
        }

        // Windows argv quoting, including paths ending in backslashes. No source path is interpolated into cmd.exe.
        internal static string QuoteArgument(string value)
        {
            var result = new StringBuilder("\""); int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { result.Append('\\', slashes * 2 + 1).Append(c); slashes = 0; continue; }
                result.Append('\\', slashes).Append(c); slashes = 0;
            }
            return result.Append('\\', slashes * 2).Append('"').ToString();
        }

        protected override void Dispose(bool disposing)
        {
            disposed = true;
            if (disposing && windowEvents != null && ThreadHelper.CheckAccess()) windowEvents.WindowActivated -= OnWindowActivated;
            if (disposing && cookie != 0 && ThreadHelper.CheckAccess()) router?.UnregisterPriorityCommandTarget(cookie);
            base.Dispose(disposing);
        }
    }
}
